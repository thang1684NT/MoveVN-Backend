using FluentAssertions;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.Logging.Abstractions;
using MoveVN.Application.Common.Interfaces;
using MoveVN.Infrastructure.Services;

namespace MoveVN.Tests;
public sealed class BookingRedisFactAttribute : FactAttribute
{
    public BookingRedisFactAttribute()
    {
        if (string.IsNullOrWhiteSpace(Environment.GetEnvironmentVariable("BOOKING_TEST_REDIS_URL")) || string.IsNullOrWhiteSpace(Environment.GetEnvironmentVariable("BOOKING_TEST_REDIS_TOKEN")))
            Skip = "Set BOOKING_TEST_REDIS_URL and BOOKING_TEST_REDIS_TOKEN to test unique lock keys.";
    }
}
public class BookingRedisIntegrationTests
{
    private sealed class ClientFactory : IHttpClientFactory, IDisposable
    {
        private readonly HttpClient client = new(new RedisTestContentTypeHandler()) { Timeout = TimeSpan.FromSeconds(15) };
        public HttpClient CreateClient(string name) => client;
        public void Dispose() => client.Dispose();
    }
    // The local SRH proxy compares Content-Type literally and rejects the valid optional charset.
    // Omit that parameter in this integration transport; production HTTP behavior is unchanged.
    private sealed class RedisTestContentTypeHandler : DelegatingHandler
    {
        public RedisTestContentTypeHandler() : base(new HttpClientHandler()) { }
        protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken ct)
        {
            if (request.Content?.Headers.ContentType is { MediaType: "application/json" } type) type.CharSet = null;
            return base.SendAsync(request, ct);
        }
    }
    [BookingRedisFact]
    public async Task Redis_ConcurrentVehicleLockHasOneWinner_AndOnlyItsOwnerCanRelease()
    {
        using var clients = new ClientFactory();
        var config = new ConfigurationBuilder().AddInMemoryCollection(new Dictionary<string,string?> {
            ["UPSTASH_REDIS_REST_URL"] = Environment.GetEnvironmentVariable("BOOKING_TEST_REDIS_URL"),
            ["UPSTASH_REDIS_REST_TOKEN"] = Environment.GetEnvironmentVariable("BOOKING_TEST_REDIS_TOKEN")
        }).Build();
        var service = new RedisLockService(config, clients, NullLogger<RedisLockService>.Instance);
        // No application booking IDs or existing Redis keys are touched. Locks expire even if test fails.
        var key = "movevn:test:booking:vehicle:" + Guid.NewGuid().ToString("N");
        RedisLock? owner = null;
        try
        {
            var results = await Task.WhenAll(Enumerable.Range(0, 12).Select(_ => service.AcquireLockAsync(key, TimeSpan.FromSeconds(30))));
            results.Count(r => r != null).Should().Be(1);
            owner = results.Single(r => r != null)!;
            await service.ReleaseLockAsync(new RedisLock(key, "wrong-owner", DateTime.UtcNow));
            (await service.AcquireLockAsync(key, TimeSpan.FromSeconds(30))).Should().BeNull();
            await service.ReleaseLockAsync(owner);
            owner = await service.AcquireLockAsync(key, TimeSpan.FromSeconds(30));
            owner.Should().NotBeNull();
        }
        finally { if (owner != null) await service.ReleaseLockAsync(owner); }
    }
}
