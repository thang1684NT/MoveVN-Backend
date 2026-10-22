using Microsoft.Data.Sqlite;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Infrastructure;
using Microsoft.EntityFrameworkCore.Migrations;
using Microsoft.Extensions.Logging.Abstractions;
using MoveVN.Api.Extensions;
using MoveVN.Infrastructure.Persistence;

namespace MoveVN.Tests;

// P0: startup must NOT auto-apply migrations unless explicitly opted in, and must
// refuse migration against production-looking hosts. No production DB is contacted.
public class StartupMigrationGuardTests
{
    private const string ProdConnection =
        "Host=aws-1-ap-southeast-1.pooler.supabase.com;Port=5432;Database=postgres;Username=postgres.x;Password=secret";

    // ---------------- Pure policy ----------------

    [Fact]
    public void AutoMigrate_disabled_skips_even_on_production_host()
    {
        var plan = StartupMigrationPolicy.Evaluate(autoMigrateEnabled: false, allowProduction: false, ProdConnection);
        Assert.Equal(StartupMigrationDecision.Skip, plan.Decision);
    }

    [Fact]
    public void AutoMigrate_enabled_blocks_production_host_without_explicit_allow()
    {
        var plan = StartupMigrationPolicy.Evaluate(autoMigrateEnabled: true, allowProduction: false, ProdConnection);
        Assert.Equal(StartupMigrationDecision.BlockedProduction, plan.Decision);
    }

    [Fact]
    public void AutoMigrate_enabled_blocks_remote_host_even_without_supabase_marker()
    {
        var plan = StartupMigrationPolicy.Evaluate(true, false, "Host=db.internal.example.com;Database=movevn;Username=app");
        Assert.Equal(StartupMigrationDecision.BlockedProduction, plan.Decision);
    }

    [Fact]
    public void AutoMigrate_enabled_applies_for_loopback_test_host()
    {
        var plan = StartupMigrationPolicy.Evaluate(true, false, "Host=127.0.0.1;Port=5433;Database=movevn_dev_sponsor_test;Username=postgres");
        Assert.Equal(StartupMigrationDecision.Apply, plan.Decision);
    }

    [Fact]
    public void AutoMigrate_enabled_applies_for_production_host_only_when_explicitly_allowed()
    {
        var plan = StartupMigrationPolicy.Evaluate(true, true, ProdConnection);
        Assert.Equal(StartupMigrationDecision.Apply, plan.Decision);
    }

    [Theory]
    [InlineData("Host=aws-1-ap-southeast-1.pooler.supabase.com;Database=postgres")]
    [InlineData("Server=prod-db.example.com;Database=movevn")]
    [InlineData("postgres://user:pass@aws-1-ap-southeast-1.pooler.supabase.com:5432/postgres")]
    public void LooksLikeProduction_flags_remote_targets(string cs)
    {
        Assert.True(StartupMigrationPolicy.LooksLikeProduction(cs));
    }

    [Theory]
    [InlineData("Host=localhost;Database=movevn")]
    [InlineData("Host=127.0.0.1;Port=5433;Database=movevn_dev_sponsor_test")]
    [InlineData("Data Source=:memory:")]
    [InlineData("Data Source=C:\\tmp\\movevn.db;Pooling=false")]
    public void LooksLikeProduction_allows_local_targets(string cs)
    {
        Assert.False(StartupMigrationPolicy.LooksLikeProduction(cs));
    }

    [Fact]
    public void TryGetHost_parses_various_forms()
    {
        Assert.Equal("aws-1-ap-southeast-1.pooler.supabase.com", StartupMigrationPolicy.TryGetHost(ProdConnection));
        Assert.Equal("prod-db.example.com", StartupMigrationPolicy.TryGetHost(" Server = prod-db.example.com ;Database=x"));
        Assert.Equal("host.example.com", StartupMigrationPolicy.TryGetHost("postgres://u:p@host.example.com:5432/db"));
        Assert.Null(StartupMigrationPolicy.TryGetHost("Data Source=:memory:"));
        Assert.Null(StartupMigrationPolicy.TryGetHost(null));
    }

    // ---------------- Runner (real decisions, no network) ----------------

    [Fact]
    public async Task Runner_blocks_production_and_does_not_touch_database()
    {
        // Npgsql options pointing at a production-looking host. Because the decision is
        // BlockedProduction the runner must return before any DB access (no connection).
        var options = new DbContextOptionsBuilder<AppDbContext>()
            .UseNpgsql(ProdConnection)
            .Options;
        await using var db = new AppDbContext(options);

        var plan = await StartupMigrationRunner.RunAsync(db, NullLogger.Instance, autoMigrateEnabled: true, allowProduction: false);

        Assert.Equal(StartupMigrationDecision.BlockedProduction, plan.Decision);
    }

    [Fact]
    public async Task Runner_skips_without_applying_when_auto_migrate_disabled()
    {
        await using var connection = new SqliteConnection("Data Source=:memory:");
        await connection.OpenAsync();
        var options = new DbContextOptionsBuilder<AppDbContext>().UseSqlite(connection).Options;
        await using var db = new AppDbContext(options);

        var plan = await StartupMigrationRunner.RunAsync(db, NullLogger.Instance, autoMigrateEnabled: false, allowProduction: false);

        Assert.Equal(StartupMigrationDecision.Skip, plan.Decision);
        Assert.False(await TableExistsAsync(db, "sponsor_obligations"));
        Assert.False(await TableExistsAsync(db, "booking_fee_receivables"));
    }

    [Fact]
    public async Task Runner_applies_on_local_target_when_enabled()
    {
        await using var connection = new SqliteConnection("Data Source=:memory:");
        await connection.OpenAsync();
        var options = new DbContextOptionsBuilder<AppDbContext>().UseSqlite(connection).Options;
        await using var db = new AppDbContext(options);

        // Pre-mark every migration applied so MigrateAsync is a no-op (keeps this test
        // independent of provider-specific migration SQL).
        var assembly = db.GetService<IMigrationsAssembly>();
        var history = db.GetService<IHistoryRepository>();
        await db.Database.ExecuteSqlRawAsync(history.GetCreateScript());
        foreach (var id in assembly.Migrations.Keys)
            await db.Database.ExecuteSqlRawAsync(
                $"INSERT INTO \"__EFMigrationsHistory\" (\"MigrationId\", \"ProductVersion\") VALUES ('{id}', '8.0.8')");

        var plan = await StartupMigrationRunner.RunAsync(db, NullLogger.Instance, autoMigrateEnabled: true, allowProduction: false);

        Assert.Equal(StartupMigrationDecision.Apply, plan.Decision);
    }

    private static async Task<bool> TableExistsAsync(AppDbContext db, string table)
    {
        var connection = db.Database.GetDbConnection();
        await using var command = connection.CreateCommand();
        command.CommandText = "SELECT COUNT(*) FROM sqlite_master WHERE type='table' AND name=$name";
        var parameter = command.CreateParameter();
        parameter.ParameterName = "$name";
        parameter.Value = table;
        command.Parameters.Add(parameter);
        return Convert.ToInt32(await command.ExecuteScalarAsync()) == 1;
    }
}
