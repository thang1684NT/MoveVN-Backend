using System.Net;
using System.Text;
using FluentAssertions;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.Logging.Abstractions;
using MoveVN.Infrastructure.Services;
using Xunit;

namespace MoveVN.Tests;

public class RedisLockServiceTests
{
    private sealed class StubHttpClientFactory(HttpMessageHandler handler) : IHttpClientFactory
    {
        public HttpClient CreateClient(string name) => new(handler, disposeHandler: false);
    }

    private sealed class RecordingHandler(Func<HttpRequestMessage, HttpResponseMessage> responder) : HttpMessageHandler
    {
        public List<string> Bodies { get; } = [];

        protected override async Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken)
        {
            Bodies.Add(request.Content is null ? string.Empty : await request.Content.ReadAsStringAsync(cancellationToken));
            return responder(request);
        }
    }

    private static RedisLockService Create(IConfiguration configuration, HttpMessageHandler handler)
        => new(configuration, new StubHttpClientFactory(handler), NullLogger<RedisLockService>.Instance);

    private static IConfiguration Configuration(string? url, string? token = "test-token")
        => new ConfigurationBuilder().AddInMemoryCollection(new Dictionary<string, string?>
        {
            ["UPSTASH_REDIS_REST_URL"] = url,
            ["UPSTASH_REDIS_REST_TOKEN"] = token
        }).Build();

    private static HttpResponseMessage Json(string body)
        => new(HttpStatusCode.OK) { Content = new StringContent(body, Encoding.UTF8, "application/json") };

    [Fact]
    public async Task AcquireLock_Unconfigured_FailsOpenWithNoOpLock_AndReleaseSkipsRedis()
    {
        var handler = new RecordingHandler(_ => throw new InvalidOperationException("HTTP must not be called."));
        var service = Create(Configuration(url: null, token: null), handler);

        var lockObj = await service.AcquireLockAsync("booking:vehicle:1", TimeSpan.FromSeconds(5));

        lockObj.Should().NotBeNull();
        lockObj!.IsNoOp.Should().BeTrue();
        await service.ReleaseLockAsync(lockObj);
        handler.Bodies.Should().BeEmpty();
    }

    [Fact]
    public async Task AcquireLock_RedisOutage_FailsOpenWithNoOpLock()
    {
        var handler = new RecordingHandler(_ => throw new HttpRequestException("upstash down"));
        var service = Create(Configuration("https://example.upstash.io"), handler);

        var lockObj = await service.AcquireLockAsync("booking:vehicle:1", TimeSpan.FromSeconds(5));

        lockObj.Should().NotBeNull();
        lockObj!.IsNoOp.Should().BeTrue();
        await service.ReleaseLockAsync(lockObj);
        handler.Bodies.Should().HaveCount(1, "chỉ lần SET bị lỗi, release của lock no-op phải bỏ qua");
    }

    [Fact]
    public async Task AcquireLock_KeyHeldByAnotherOwner_FailsClosed()
    {
        var handler = new RecordingHandler(_ => Json("{\"result\":null}"));
        var service = Create(Configuration("https://example.upstash.io"), handler);

        var lockObj = await service.AcquireLockAsync("booking:vehicle:1", TimeSpan.FromSeconds(5));

        lockObj.Should().BeNull("Redis khoẻ nhưng key đang bị giữ thì phải fail-closed");
    }

    [Fact]
    public async Task AcquireLock_Succeeds_ReturnsRealLock_AndReleaseUsesCompareAndDelete()
    {
        var handler = new RecordingHandler(_ => Json("{\"result\":\"OK\"}"));
        var service = Create(Configuration("https://example.upstash.io"), handler);

        var lockObj = await service.AcquireLockAsync("booking:vehicle:1", TimeSpan.FromSeconds(5));

        lockObj.Should().NotBeNull();
        lockObj!.IsNoOp.Should().BeFalse();
        await service.ReleaseLockAsync(lockObj);
        handler.Bodies.Should().HaveCount(2);
        handler.Bodies[0].Should().Contain("\"SET\"");
        handler.Bodies[1].Should().Contain("EVAL");
    }
}
