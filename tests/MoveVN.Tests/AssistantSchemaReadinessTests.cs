using System.Net;
using System.Text.Json;
using FluentAssertions;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.TestHost;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Infrastructure;
using Microsoft.EntityFrameworkCore.Migrations;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Diagnostics.HealthChecks;
using Microsoft.Extensions.Logging.Abstractions;
using MoveVN.Api.Middleware;
using MoveVN.Api.Services;
using MoveVN.Application.Modules.Assistant;
using MoveVN.Infrastructure.Persistence;
using MoveVN.Infrastructure.Persistence.Migrations;
using MoveVN.Infrastructure.Services.Assistant;
using Npgsql;

namespace MoveVN.Tests;

public sealed class AssistantSchemaReadinessTests
{
    [Theory]
    [InlineData(AssistantSchemaState.MigrationRequired, "AI_SCHEMA_NOT_READY")]
    [InlineData(AssistantSchemaState.Unavailable, "AI_STORAGE_UNAVAILABLE")]
    public async Task Missing_schema_returns_typed_503_before_accepting_or_writing(AssistantSchemaState state, string code)
    {
        var writes = 0;
        var probe = new StubReadiness(state);
        using var server = new TestServer(new WebHostBuilder().ConfigureServices(services =>
        {
            services.AddLogging();
            services.AddSingleton<IAssistantSchemaReadiness>(probe);
        }).Configure(app =>
        {
            app.UseMiddleware<GlobalExceptionMiddleware>();
            app.UseMiddleware<AssistantSchemaReadinessMiddleware>();
            app.Run(context => { writes++; context.Response.StatusCode = 202; return Task.CompletedTask; });
        }));

        var response = await server.CreateClient().PostAsync("/api/assistant/conversations/00000000-0000-0000-0000-000000000001/messages", null);

        response.StatusCode.Should().Be(HttpStatusCode.ServiceUnavailable);
        JsonDocument.Parse(await response.Content.ReadAsStringAsync()).RootElement.GetProperty("code").GetString().Should().Be(code);
        response.Headers.Location.Should().BeNull();
        response.Headers.RetryAfter!.Delta.Should().Be(TimeSpan.FromSeconds(60));
        writes.Should().Be(0);
    }

    [Theory]
    [InlineData("/api/assistant/conversations", AssistantSchemaState.Ready, 1)]
    [InlineData("/api/vehicles", AssistantSchemaState.MigrationRequired, 0)]
    [InlineData("/api/assistant-other", AssistantSchemaState.MigrationRequired, 0)]
    public async Task Ready_and_unrelated_requests_continue(string path, AssistantSchemaState state, int expectedProbes)
    {
        var probe = new StubReadiness(state);
        var writes = 0;
        using var server = new TestServer(new WebHostBuilder().ConfigureServices(services =>
        {
            services.AddLogging();
            services.AddSingleton<IAssistantSchemaReadiness>(probe);
        }).Configure(app =>
        {
            app.UseMiddleware<GlobalExceptionMiddleware>();
            app.UseMiddleware<AssistantSchemaReadinessMiddleware>();
            app.Run(context => { writes++; context.Response.StatusCode = 202; return Task.CompletedTask; });
        }));
        (await server.CreateClient().PostAsync(path, null)).StatusCode.Should().Be(HttpStatusCode.Accepted);
        writes.Should().Be(1);
        probe.Checks.Should().Be(expectedProbes);
    }

    [Fact]
    public async Task Health_reports_missing_schema_before_attempting_mongo()
    {
        var services = new ServiceCollection().AddSingleton<IAssistantSchemaReadiness>(new StubReadiness(AssistantSchemaState.MigrationRequired));
        using var provider = services.BuildServiceProvider(); // Mongo deliberately absent: the schema result must decide first.
        var check = new AssistantStorageHealthCheck(provider.GetRequiredService<IServiceScopeFactory>(), new ConfigurationBuilder().Build());

        var result = await check.CheckHealthAsync(new HealthCheckContext());

        result.Status.Should().Be(HealthStatus.Unhealthy);
        result.Description.Should().Be("Assistant database migration is required.");
    }

    [Theory]
    [InlineData(AssistantSchemaState.MigrationRequired, 0)]
    [InlineData(AssistantSchemaState.Unavailable, 0)]
    [InlineData(AssistantSchemaState.Ready, 1)]
    public async Task Scheduled_sweep_does_not_touch_processor_until_schema_is_ready(AssistantSchemaState state, int expectedCalls)
    {
        var processor = new StubProcessor();
        var job = new AssistantJob(processor, new ConfigurationBuilder().Build(), readiness: new StubReadiness(state));

        await job.RunAsync(default);

        processor.Calls.Should().Be(expectedCalls);
    }

    [Fact]
    public async Task Wake_worker_does_not_touch_processor_when_schema_is_missing()
    {
        var probe = new StubReadiness(AssistantSchemaState.MigrationRequired);
        var processor = new StubProcessor();
        using var provider = new ServiceCollection().AddSingleton<IAssistantSchemaReadiness>(probe)
            .AddSingleton<IAssistantProcessor>(processor).BuildServiceProvider();
        using var worker = new AssistantWorker(new AssistantScheduler(), provider.GetRequiredService<IServiceScopeFactory>(),
            NullLogger<AssistantWorker>.Instance, new ConfigurationBuilder().Build());

        await worker.StartAsync(default);
        await probe.Observed.Task.WaitAsync(TimeSpan.FromSeconds(3));
        await worker.StopAsync(default);

        processor.Calls.Should().Be(0);
    }

    [AssistantSchemaPostgresFact]
    public async Task Missing_partial_and_repaired_schema_are_detected_without_a_positive_cache()
    {
        var schema = "assistant_schema_" + Guid.NewGuid().ToString("N");
        var connection = new NpgsqlConnectionStringBuilder(Environment.GetEnvironmentVariable("ASSISTANT_TEST_DB")) { SearchPath = schema, Pooling = false };
        await using var db = new AppDbContext(new DbContextOptionsBuilder<AppDbContext>().UseNpgsql(connection.ConnectionString).Options);
        await db.Database.ExecuteSqlRawAsync("CREATE SCHEMA " + schema);
        try
        {
            var probe = new AssistantSchemaReadiness(db);
            (await probe.CheckAsync(default)).Should().Be(AssistantSchemaState.MigrationRequired);
            await db.Database.ExecuteSqlRawAsync("""
                CREATE TABLE "__EFMigrationsHistory"("MigrationId" text PRIMARY KEY,"ProductVersion" text NOT NULL);
                CREATE TABLE "Bookings"(id bigint PRIMARY KEY,vehicle_id bigint,status text,start_date timestamptz,end_date timestamptz);
                CREATE TABLE "CmsPages"(id int PRIMARY KEY,version int,content text);
                CREATE TABLE "Payments"(id bigint PRIMARY KEY,idempotency_key text);
                CREATE TABLE assistant_confirmations(id uuid PRIMARY KEY);
                CREATE TABLE assistant_sync_outbox(id bigint PRIMARY KEY);
                CREATE TABLE assistant_business_links(id uuid PRIMARY KEY);
                """);
            var migration = new AssistantV3DurabilityAndPolicyRevisions();
            var commands = db.GetService<IMigrationsSqlGenerator>().Generate(migration.UpOperations, db.Model);
            await using (var transaction = await db.Database.BeginTransactionAsync())
            {
                foreach (var command in commands) await db.Database.ExecuteSqlRawAsync(command.CommandText);
                await transaction.CommitAsync();
            }
            // Matching table names alone are insufficient: a completed migration is required too.
            (await probe.CheckAsync(default)).Should().Be(AssistantSchemaState.MigrationRequired);
            await db.Database.ExecuteSqlRawAsync("INSERT INTO \"__EFMigrationsHistory\" VALUES ('" + AssistantSchemaReadiness.RequiredMigration + "','8.0.8')");
            (await probe.CheckAsync(default)).Should().Be(AssistantSchemaState.Ready);
            await db.Database.ExecuteSqlRawAsync("ALTER TABLE assistant_operation_receipts DROP COLUMN required_projection_sequence");
            (await probe.CheckAsync(default)).Should().Be(AssistantSchemaState.MigrationRequired);
            await db.Database.ExecuteSqlRawAsync("ALTER TABLE assistant_operation_receipts ADD COLUMN required_projection_sequence bigint NOT NULL DEFAULT 0");
            (await probe.CheckAsync(default)).Should().Be(AssistantSchemaState.Ready);
            await db.Database.ExecuteSqlRawAsync("ALTER TABLE \"Bookings\" DROP CONSTRAINT bookings_committed_no_overlap");
            (await probe.CheckAsync(default)).Should().Be(AssistantSchemaState.MigrationRequired);
        }
        finally { await db.Database.ExecuteSqlRawAsync("DROP SCHEMA " + schema + " CASCADE"); }
    }

    [AssistantSchemaMigratedFact]
    public async Task Actual_fully_migrated_isolated_database_is_ready()
    {
        // Explicitly supplied isolated full-chain database; this test only reads catalog/history.
        await using var db = new AppDbContext(new DbContextOptionsBuilder<AppDbContext>()
            .UseNpgsql(Environment.GetEnvironmentVariable("ASSISTANT_TEST_MIGRATED_DB")).Options);
        (await new AssistantSchemaReadiness(db).CheckAsync(default)).Should().Be(AssistantSchemaState.Ready);
    }

    [Fact]
    public async Task Unreachable_local_sql_is_unavailable_rather_than_misreported_as_missing_migration()
    {
        await using var db = new AppDbContext(new DbContextOptionsBuilder<AppDbContext>()
            .UseNpgsql("Host=127.0.0.1;Port=1;Database=offline;Username=offline;Password=offline;Timeout=1;Pooling=false").Options);
        (await new AssistantSchemaReadiness(db).CheckAsync(default)).Should().Be(AssistantSchemaState.Unavailable);
    }

    private sealed class StubReadiness(AssistantSchemaState state) : IAssistantSchemaReadiness
    {
        public int Checks { get; private set; }
        public TaskCompletionSource Observed { get; } = new(TaskCreationOptions.RunContinuationsAsynchronously);
        public Task<AssistantSchemaState> CheckAsync(CancellationToken ct) { Checks++; Observed.TrySetResult(); return Task.FromResult(state); }
    }

    private sealed class StubProcessor : IAssistantProcessor
    {
        public int Calls { get; private set; }
        public Task ProcessPendingAsync(CancellationToken ct) { Calls++; return Task.CompletedTask; }
        public Task ProcessMessageAsync(Guid id, CancellationToken ct) { Calls++; return Task.CompletedTask; }
    }
}

public sealed class AssistantSchemaPostgresFactAttribute : FactAttribute
{
    public AssistantSchemaPostgresFactAttribute()
    {
        if (string.IsNullOrWhiteSpace(Environment.GetEnvironmentVariable("ASSISTANT_TEST_DB")))
            Skip = "Set ASSISTANT_TEST_DB to an isolated PostgreSQL database.";
    }
}

public sealed class AssistantSchemaMigratedFactAttribute : FactAttribute
{
    public AssistantSchemaMigratedFactAttribute()
    {
        if (string.IsNullOrWhiteSpace(Environment.GetEnvironmentVariable("ASSISTANT_TEST_MIGRATED_DB")))
            Skip = "Set ASSISTANT_TEST_MIGRATED_DB to a fully migrated isolated PostgreSQL database; catalog reads only.";
    }
}
