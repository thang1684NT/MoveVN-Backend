using System.Net.Http.Headers;
using System.Net.Http.Json;
using System.Text.Json;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.Logging;

namespace MoveVN.Infrastructure.Services.Assistant;

// Register once per process. Conversation locks and business idempotency remain separate concerns.
public sealed class AssistantCapacityCoordinator
{
    private readonly IConfiguration configuration;
    private readonly IHttpClientFactory clients;
    private readonly ILogger<AssistantCapacityCoordinator> logger;
    private readonly SemaphoreSlim conversations;
    public int MaxConcurrentConversations { get; }
    public SemaphoreSlim DbReads { get; } = new(2, 2);

    public AssistantCapacityCoordinator(IConfiguration configuration, IHttpClientFactory clients, ILogger<AssistantCapacityCoordinator> logger)
    {
        this.configuration = configuration;
        this.clients = clients;
        this.logger = logger;
        MaxConcurrentConversations = Math.Clamp(configuration.GetValue("Assistant:MaxConcurrentConversations", 2), 1, 32);
        conversations = new(MaxConcurrentConversations, MaxConcurrentConversations);
    }

    public async Task<AssistantCapacityLease?> AcquireAsync(DateTime deadline, CancellationToken ct)
    {
        var remaining = deadline - DateTime.UtcNow;
        if (remaining <= TimeSpan.Zero || !await conversations.WaitAsync(remaining, ct)) return null;
        var transferred = false;
        try
        {
            if (configuration.GetValue("Assistant:ReplicaCount", 1) <= 1)
            {
                transferred = true;
                return new AssistantCapacityLease(deadline, () => conversations.Release());
            }
            // Never silently increase global concurrency when Redis is missing or unavailable.
            if (!Uri.TryCreate(configuration["UPSTASH_REDIS_REST_URL"], UriKind.Absolute, out var uri)
                || uri.Scheme != "https" || string.IsNullOrWhiteSpace(configuration["UPSTASH_REDIS_REST_TOKEN"])) return null;
            var owner = Guid.NewGuid().ToString("N");
            while (DateTime.UtcNow < deadline)
            {
                for (var slot = 0; slot < MaxConcurrentConversations; slot++)
                {
                    var key = $"movevn:assistant:capacity:v3:{slot}";
                    var result = await CommandAsync(["SET", key, owner, "NX", "PX", LeaseMilliseconds(deadline)], deadline, ct);
                    if (result.ValueKind != JsonValueKind.String || result.GetString() != "OK") continue;
                    transferred = true;
                    return new AssistantCapacityLease(deadline, () => conversations.Release(),
                        async token => (await CommandAsync(["EVAL", RenewScript, "1", key, owner, LeaseMilliseconds(deadline)], deadline, token)).GetInt64() == 1,
                        async token => { await CommandAsync(["EVAL", ReleaseScript, "1", key, owner], DateTime.UtcNow.AddSeconds(3), token); }, logger);
                }
                remaining = deadline - DateTime.UtcNow;
                if (remaining > TimeSpan.Zero) await Task.Delay(remaining < TimeSpan.FromMilliseconds(250) ? remaining : TimeSpan.FromMilliseconds(250), ct);
            }
            return null;
        }
        catch (OperationCanceledException) when (ct.IsCancellationRequested) { throw; }
        catch (Exception ex) when (ex is HttpRequestException or JsonException or InvalidOperationException or OperationCanceledException)
        {
            logger.LogWarning("Assistant capacity unavailable ({ErrorType})", ex.GetType().Name);
            return null;
        }
        finally { if (!transferred) conversations.Release(); }
    }

    private const string RenewScript = "if redis.call('GET',KEYS[1]) == ARGV[1] then return redis.call('PEXPIRE',KEYS[1],ARGV[2]) else return 0 end";
    private const string ReleaseScript = "if redis.call('GET',KEYS[1]) == ARGV[1] then return redis.call('DEL',KEYS[1]) else return 0 end";
    private static long LeaseMilliseconds(DateTime deadline) => Math.Clamp((long)Math.Ceiling((deadline - DateTime.UtcNow).TotalMilliseconds), 1, 15000);

    private async Task<JsonElement> CommandAsync(object[] command, DateTime deadline, CancellationToken ct)
    {
        using var budget = CancellationTokenSource.CreateLinkedTokenSource(ct);
        var remaining = deadline - DateTime.UtcNow;
        if (remaining <= TimeSpan.Zero) throw new OperationCanceledException();
        budget.CancelAfter(remaining < TimeSpan.FromSeconds(3) ? remaining : TimeSpan.FromSeconds(3));
        using var request = new HttpRequestMessage(HttpMethod.Post, configuration["UPSTASH_REDIS_REST_URL"]!.TrimEnd('/')) { Content = JsonContent.Create(command) };
        request.Headers.Authorization = new AuthenticationHeaderValue("Bearer", configuration["UPSTASH_REDIS_REST_TOKEN"]);
        using var response = await clients.CreateClient("UpstashRedis").SendAsync(request, budget.Token);
        response.EnsureSuccessStatusCode();
        using var document = await JsonDocument.ParseAsync(await response.Content.ReadAsStreamAsync(budget.Token), cancellationToken: budget.Token);
        if (document.RootElement.TryGetProperty("error", out _) || !document.RootElement.TryGetProperty("result", out var result)) throw new JsonException("Invalid capacity response");
        return result.Clone();
    }
}

public sealed class AssistantCapacityLease : IAsyncDisposable
{
    private readonly CancellationTokenSource lifetime = new();
    private readonly CancellationTokenSource lost = new();
    private readonly Action releaseLocal;
    private readonly Func<CancellationToken, Task>? releaseRemote;
    private readonly Task renewal;
    private int disposed;
    public CancellationToken LostToken { get; }

    internal AssistantCapacityLease(DateTime deadline, Action releaseLocal, Func<CancellationToken, Task<bool>>? renew = null,
        Func<CancellationToken, Task>? releaseRemote = null, ILogger? logger = null)
    {
        this.releaseLocal = releaseLocal;
        this.releaseRemote = releaseRemote;
        LostToken = lost.Token;
        var remaining = deadline - DateTime.UtcNow;
        lost.CancelAfter(remaining > TimeSpan.Zero ? remaining : TimeSpan.Zero);
        renewal = renew == null ? Task.CompletedTask : RenewAsync(renew, logger);
    }

    private async Task RenewAsync(Func<CancellationToken, Task<bool>> renew, ILogger? logger)
    {
        try
        {
            using var linked = CancellationTokenSource.CreateLinkedTokenSource(lifetime.Token, lost.Token);
            while (!linked.IsCancellationRequested)
            {
                await Task.Delay(TimeSpan.FromSeconds(5), linked.Token);
                if (!await renew(linked.Token)) { lost.Cancel(); return; }
            }
        }
        catch (OperationCanceledException) when (lifetime.IsCancellationRequested || lost.IsCancellationRequested) { }
        catch (Exception ex)
        {
            logger?.LogWarning("Assistant capacity lease lost ({ErrorType})", ex.GetType().Name);
            lost.Cancel();
        }
    }

    public async ValueTask DisposeAsync()
    {
        if (Interlocked.Exchange(ref disposed, 1) != 0) return;
        lifetime.Cancel();
        lost.Cancel();
        try
        {
            await renewal;
            if (releaseRemote != null)
            {
                using var timeout = new CancellationTokenSource(TimeSpan.FromSeconds(3));
                try { await releaseRemote(timeout.Token); } catch (Exception) { /* Owner token + TTL safely releases an unreachable permit. */ }
            }
        }
        finally { releaseLocal(); lifetime.Dispose(); lost.Dispose(); }
    }
}
