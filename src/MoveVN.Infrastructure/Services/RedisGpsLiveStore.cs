using System.Net.Http.Headers;
using System.Net.Http.Json;
using System.Text.Json;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.Logging;
using MoveVN.Application.Modules.GpsTracking.Interfaces;
using MoveVN.Infrastructure.Caching;

namespace MoveVN.Infrastructure.Services;

/// <summary>
/// Lưu vị trí "sống" của booking trên Upstash Redis (REST) với TTL — cùng pattern
/// với RedisTokenSessionService. Redis chết thì bỏ qua lặng lẽ: luồng realtime
/// vẫn chạy, chỉ là chủ xe phải xem vị trí cuối từ session thay vì vị trí mới nhất.
/// </summary>
public class RedisGpsLiveStore : IGpsLivePositionStore
{
    private const string HttpClientName = "UpstashRedis";
    private readonly IConfiguration _configuration;
    private readonly IHttpClientFactory _httpClientFactory;
    private readonly ILogger<RedisGpsLiveStore> _logger;

    public RedisGpsLiveStore(
        IConfiguration configuration,
        IHttpClientFactory httpClientFactory,
        ILogger<RedisGpsLiveStore> logger)
    {
        _configuration = configuration;
        _httpClientFactory = httpClientFactory;
        _logger = logger;
    }

    public async Task SetAsync(GpsLivePosition position, TimeSpan ttl, CancellationToken cancellationToken = default)
    {
        if (!IsConfigured())
        {
            return;
        }

        try
        {
            var ttlSeconds = Math.Max(1, (long)Math.Ceiling(ttl.TotalSeconds));
            await SendCommandAsync(
            [
                "SET",
                RedisKeys.GpsLive(position.BookingId),
                JsonSerializer.Serialize(position),
                "EX",
                ttlSeconds
            ], cancellationToken);
        }
        catch (Exception exception) when (IsUpstashFailure(exception, cancellationToken))
        {
            _logger.LogWarning(exception, "Upstash Redis is unavailable. GPS live position for booking {BookingId} was not cached.", position.BookingId);
        }
    }

    public async Task<GpsLivePosition?> GetAsync(long bookingId, CancellationToken cancellationToken = default)
    {
        if (!IsConfigured())
        {
            return null;
        }

        try
        {
            var result = await SendCommandAsync(["GET", RedisKeys.GpsLive(bookingId)], cancellationToken);
            return result.ValueKind == JsonValueKind.String
                ? result.Deserialize<GpsLivePosition>()
                : null;
        }
        catch (Exception exception) when (IsUpstashFailure(exception, cancellationToken))
        {
            _logger.LogWarning(exception, "Upstash Redis is unavailable. GPS live position for booking {BookingId} falls back to session.", bookingId);
            return null;
        }
    }

    private bool IsConfigured()
        => !string.IsNullOrWhiteSpace(_configuration["UPSTASH_REDIS_REST_URL"])
            && !string.IsNullOrWhiteSpace(_configuration["UPSTASH_REDIS_REST_TOKEN"]);

    private async Task<JsonElement> SendCommandAsync(object[] command, CancellationToken cancellationToken)
    {
        var restUrl = _configuration["UPSTASH_REDIS_REST_URL"]
            ?? throw new InvalidOperationException("UPSTASH_REDIS_REST_URL is not configured.");
        var restToken = _configuration["UPSTASH_REDIS_REST_TOKEN"]
            ?? throw new InvalidOperationException("UPSTASH_REDIS_REST_TOKEN is not configured.");

        using var request = new HttpRequestMessage(HttpMethod.Post, restUrl.TrimEnd('/'))
        {
            Content = JsonContent.Create(command)
        };
        request.Headers.Authorization = new AuthenticationHeaderValue("Bearer", restToken);

        var client = _httpClientFactory.CreateClient(HttpClientName);
        using var response = await client.SendAsync(request, cancellationToken);
        response.EnsureSuccessStatusCode();

        using var payload = await JsonDocument.ParseAsync(
            await response.Content.ReadAsStreamAsync(cancellationToken),
            cancellationToken: cancellationToken);

        if (!payload.RootElement.TryGetProperty("result", out var result))
        {
            throw new JsonException("Upstash Redis response does not contain a result.");
        }

        return result.Clone();
    }

    private static bool IsUpstashFailure(Exception exception, CancellationToken cancellationToken)
        => exception is HttpRequestException
            or JsonException
            or InvalidOperationException
            || exception is TaskCanceledException && !cancellationToken.IsCancellationRequested;
}
