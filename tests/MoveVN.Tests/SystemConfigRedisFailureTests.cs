using System.Net;
using System.Text;
using System.Text.Json;
using FluentAssertions;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.Logging.Abstractions;
using MoveVN.Application.Modules.SystemConfigs.DTOs;
using MoveVN.Domain.Entities;
using MoveVN.Infrastructure.Persistence;
using MoveVN.Infrastructure.Services;

namespace MoveVN.Tests;

public sealed class SystemConfigRedisFailureTests
{
    [Theory]
    [InlineData("GET")]
    [InlineData("SET")]
    public async Task Cache_internal_cancellation_falls_back_to_sql_and_does_not_fail_the_read(string failedCommand)
    {
        await using var fixture = await Fixture.CreateAsync((command, _) => command == failedCommand
            ? Task.FromException<HttpResponseMessage>(new OperationCanceledException("Optional cache operation expired.", new CancellationToken(true)))
            : Reply("{\"result\":null}"));

        (await fixture.Service.GetIntAsync(SystemConfigKeys.CheckInReminderHours, 2)).Should().Be(7);
        fixture.Commands.Should().Contain("GET").And.Contain("SET");
    }

    [Fact]
    public async Task Cache_invalidation_internal_cancellation_does_not_hide_a_successful_sql_update()
    {
        await using var fixture = await Fixture.CreateAsync((_, _) =>
            Task.FromException<HttpResponseMessage>(new OperationCanceledException("Optional cache operation expired.", new CancellationToken(true))));

        var result = await fixture.Service.UpdateAsync(Update("9"), updatedBy: null);

        result.Single(x => x.ConfigKey == SystemConfigKeys.CheckInReminderHours).ConfigValue.Should().Be("9");
        fixture.Commands.Should().Equal("DEL");
    }

    [Fact]
    public async Task Actual_httpclient_timeout_is_a_cache_miss_and_sql_value_is_returned()
    {
        await using var fixture = await Fixture.CreateAsync(async (_, ct) =>
        {
            await Task.Delay(Timeout.InfiniteTimeSpan, ct);
            return new HttpResponseMessage(HttpStatusCode.OK);
        }, TimeSpan.FromMilliseconds(25));

        (await fixture.Service.GetIntAsync(SystemConfigKeys.CheckInReminderHours, 2)).Should().Be(7);
        fixture.Commands.Should().Equal("GET", "SET");
    }

    [Theory]
    [InlineData("GET")]
    [InlineData("SET")]
    public async Task Caller_cancellation_is_not_converted_to_a_successful_read(string cancelledCommand)
    {
        using var caller = new CancellationTokenSource();
        await using var fixture = await Fixture.CreateAsync((command, ct) =>
        {
            if (command != cancelledCommand) return Reply("{\"result\":null}");
            caller.Cancel();
            ct.ThrowIfCancellationRequested();
            return Reply("{\"result\":null}");
        });

        var read = () => fixture.Service.GetIntAsync(SystemConfigKeys.CheckInReminderHours, 2, caller.Token);

        await read.Should().ThrowAsync<OperationCanceledException>();
        fixture.Commands.Should().EndWith(cancelledCommand);
    }

    [Fact]
    public async Task Caller_cancellation_during_invalidation_propagates_after_sql_commit()
    {
        using var caller = new CancellationTokenSource();
        await using var fixture = await Fixture.CreateAsync((_, ct) =>
        {
            caller.Cancel();
            ct.ThrowIfCancellationRequested();
            return Reply("{\"result\":null}");
        });

        var update = () => fixture.Service.UpdateAsync(Update("9"), null, caller.Token);

        await update.Should().ThrowAsync<OperationCanceledException>();
        (await fixture.Db.SystemConfig.AsNoTracking().SingleAsync(x => x.ConfigKey == SystemConfigKeys.CheckInReminderHours))
            .ConfigValue.Should().Be("9");
        fixture.Commands.Should().Equal("DEL");
    }

    [Fact]
    public async Task Caller_cancelled_transport_error_does_not_start_sql_fallback()
    {
        using var caller = new CancellationTokenSource();
        await using var fixture = await Fixture.CreateAsync((_, _) =>
        {
            caller.Cancel();
            return Task.FromException<HttpResponseMessage>(new HttpRequestException("Cancelled transport request."));
        });

        var read = () => fixture.Service.GetIntAsync(SystemConfigKeys.CheckInReminderHours, 2, caller.Token);

        await read.Should().ThrowAsync<OperationCanceledException>();
        fixture.Commands.Should().Equal("GET");
    }

    private static UpdateSystemConfigRequest Update(string value) => new()
    {
        Items = [new() { ConfigKey = SystemConfigKeys.CheckInReminderHours, ConfigValue = value }]
    };
    private static Task<HttpResponseMessage> Reply(string json) => Task.FromResult(new HttpResponseMessage(HttpStatusCode.OK)
        { Content = new StringContent(json, Encoding.UTF8, "application/json") });

    private sealed class Fixture : IAsyncDisposable
    {
        public ConfigContext Db { get; }
        public SystemConfigService Service { get; }
        public List<string> Commands { get; } = [];
        private readonly HttpClient client;
        private Fixture(Func<string, CancellationToken, Task<HttpResponseMessage>> respond, TimeSpan? timeout)
        {
            Db = new ConfigContext(new DbContextOptionsBuilder<AppDbContext>().UseInMemoryDatabase(Guid.NewGuid().ToString()).Options);
            client = new HttpClient(new Handler(async (request, ct) =>
            {
                var payload = await request.Content!.ReadAsStringAsync(ct);
                var command = JsonDocument.Parse(payload).RootElement[0].GetString()!;
                Commands.Add(command);
                return await respond(command, ct);
            })) { Timeout = timeout ?? TimeSpan.FromSeconds(2) };
            var config = new ConfigurationBuilder().AddInMemoryCollection(new Dictionary<string, string?>
            {
                ["UPSTASH_REDIS_REST_URL"] = "https://cache.example.invalid",
                ["UPSTASH_REDIS_REST_TOKEN"] = "test-only-token"
            }).Build();
            Service = new SystemConfigService(Db, new Factory(client), config, null!, NullLogger<SystemConfigService>.Instance);
        }
        public static async Task<Fixture> CreateAsync(Func<string, CancellationToken, Task<HttpResponseMessage>> respond, TimeSpan? timeout = null)
        {
            var fixture = new Fixture(respond, timeout);
            fixture.Db.SystemConfig.AddRange(SystemConfigKeys.Definitions.Select(definition => new SystemConfig
            {
                ConfigKey = definition.ConfigKey,
                ConfigValue = definition.ConfigKey == SystemConfigKeys.CheckInReminderHours ? "7" : definition.DefaultValue,
                DataType = definition.DataType, Description = definition.Description
            }));
            await fixture.Db.SaveChangesAsync();
            return fixture;
        }
        public async ValueTask DisposeAsync() { client.Dispose(); await Db.DisposeAsync(); }
    }

    private sealed class ConfigContext(DbContextOptions<AppDbContext> options) : AppDbContext(options)
    {
        protected override void OnModelCreating(ModelBuilder builder)
        {
            base.OnModelCreating(builder);
            foreach (var type in builder.Model.GetEntityTypes().Select(x => x.ClrType).ToArray())
                if (type != typeof(SystemConfig)) builder.Ignore(type);
        }
    }
    private sealed class Factory(HttpClient client) : IHttpClientFactory { public HttpClient CreateClient(string name) => client; }
    private sealed class Handler(Func<HttpRequestMessage, CancellationToken, Task<HttpResponseMessage>> send) : HttpMessageHandler
    {
        protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken) => send(request, cancellationToken);
    }
}
