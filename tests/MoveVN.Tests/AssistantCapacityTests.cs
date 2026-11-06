using System.Net;
using System.Net.Http.Json;
using System.Text.Json;
using FluentAssertions;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.Logging.Abstractions;
using MoveVN.Infrastructure.Services.Assistant;

namespace MoveVN.Tests;

public sealed class AssistantCapacityTests
{
    [Fact]
    public async Task Local_capacity_obeys_deadline_and_releases_once()
    {
        var coordinator = Coordinator(new Redis(), replicas: 1);
        var first = await coordinator.AcquireAsync(DateTime.UtcNow.AddSeconds(5), default);
        first.Should().NotBeNull();
        (await coordinator.AcquireAsync(DateTime.UtcNow.AddMilliseconds(30), default)).Should().BeNull();
        await first!.DisposeAsync(); await first.DisposeAsync();
        await using var next = await coordinator.AcquireAsync(DateTime.UtcNow.AddSeconds(1), default);
        next.Should().NotBeNull();
    }

    [Fact]
    public async Task Two_replicas_share_one_global_slot_and_cannot_release_another_owner()
    {
        var redis = new Redis();
        var first = await Coordinator(redis).AcquireAsync(DateTime.UtcNow.AddSeconds(10), default);
        first.Should().NotBeNull();
        (await Coordinator(redis).AcquireAsync(DateTime.UtcNow.AddMilliseconds(40), default)).Should().BeNull();
        redis.Steal();
        await first!.DisposeAsync();
        redis.Count.Should().Be(1);
    }

    [Fact]
    public async Task Missing_or_unavailable_redis_never_falls_back_to_local_multi_replica_capacity()
    {
        var missing = new AssistantCapacityCoordinator(new ConfigurationBuilder().AddInMemoryCollection(new Dictionary<string, string?> { ["Assistant:ReplicaCount"] = "2" }).Build(), new Redis(), NullLogger<AssistantCapacityCoordinator>.Instance);
        (await missing.AcquireAsync(DateTime.UtcNow.AddSeconds(1), default)).Should().BeNull();
        (await Coordinator(new Redis { Unavailable = true }).AcquireAsync(DateTime.UtcNow.AddSeconds(1), default)).Should().BeNull();
    }

    [Fact]
    public async Task Caller_cancellation_does_not_wait_for_a_full_slot_deadline()
    {
        var coordinator = Coordinator(new Redis(), replicas: 1);
        await using var first = await coordinator.AcquireAsync(DateTime.UtcNow.AddSeconds(10), default);
        using var cancellation = new CancellationTokenSource(TimeSpan.FromMilliseconds(20));
        var action = () => coordinator.AcquireAsync(DateTime.UtcNow.AddSeconds(10), cancellation.Token);
        await action.Should().ThrowAsync<OperationCanceledException>();
    }

    [Fact]
    public async Task Renewal_loss_cancels_the_running_lease()
    {
        var redis = new Redis();
        await using var lease = await Coordinator(redis).AcquireAsync(DateTime.UtcNow.AddSeconds(12), default);
        redis.Steal();
        var action = async () => await Task.Delay(TimeSpan.FromSeconds(8), lease!.LostToken);
        await action.Should().ThrowAsync<OperationCanceledException>();
    }

    private static AssistantCapacityCoordinator Coordinator(Redis redis, int replicas = 2) => new(new ConfigurationBuilder().AddInMemoryCollection(new Dictionary<string, string?>
    {
        ["Assistant:MaxConcurrentConversations"] = "1", ["Assistant:ReplicaCount"] = replicas.ToString(),
        ["UPSTASH_REDIS_REST_URL"] = "https://redis.test.invalid", ["UPSTASH_REDIS_REST_TOKEN"] = "test-only"
    }).Build(), redis, NullLogger<AssistantCapacityCoordinator>.Instance);

    private sealed class Redis : IHttpClientFactory
    {
        private readonly Dictionary<string, string> slots = [];
        public bool Unavailable { get; init; }
        public int Count { get { lock (slots) return slots.Count; } }
        public void Steal() { lock (slots) foreach (var key in slots.Keys.ToArray()) slots[key] = "another-owner"; }
        public HttpClient CreateClient(string name) => new(new Handler(this));
        private sealed class Handler(Redis redis) : HttpMessageHandler
        {
            protected override async Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken ct)
            {
                if (redis.Unavailable) return new(HttpStatusCode.ServiceUnavailable);
                var command = await request.Content!.ReadFromJsonAsync<JsonElement[]>(ct);
                object? result;
                lock (redis.slots)
                {
                    if (command![0].GetString() == "SET")
                    {
                        var key = command[1].GetString()!;
                        result = redis.slots.TryAdd(key, command[2].GetString()!) ? "OK" : null;
                    }
                    else
                    {
                        var key = command[3].GetString()!;
                        var owned = redis.slots.TryGetValue(key, out var value) && value == command[4].GetString();
                        result = owned ? 1 : 0;
                        if (owned && command[1].GetString()!.Contains("'DEL'", StringComparison.Ordinal)) redis.slots.Remove(key);
                    }
                }
                return new(HttpStatusCode.OK) { Content = JsonContent.Create(new { result }) };
            }
        }
    }
}
