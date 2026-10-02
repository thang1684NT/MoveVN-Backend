using System.Net.Http.Headers;
using System.Net.Http.Json;
using System.Text.Json;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.Logging;
using MoveVN.Application.Modules.DynamicPricing.Interfaces;

namespace MoveVN.Infrastructure.Services;

public sealed class UpstashDynamicPricingCache : IDynamicPricingCache
{
    private const string HttpClientName = "UpstashRedis";
    private readonly IConfiguration _configuration;
    private readonly IHttpClientFactory _httpClientFactory;
    private readonly ILogger<UpstashDynamicPricingCache> _logger;
    private readonly JsonSerializerOptions _jsonOptions = new(JsonSerializerDefaults.Web);

    public UpstashDynamicPricingCache(
        IConfiguration configuration,
        IHttpClientFactory httpClientFactory,
        ILogger<UpstashDynamicPricingCache> logger)
    {
        _configuration = configuration;
        _httpClientFactory = httpClientFactory;
        _logger = logger;
    }

    public async Task<T?> GetAsync<T>(string key, CancellationToken cancellationToken = default) where T : class
    {
        if (!IsConfigured()) return null;
        try
        {
            var result = await SendCommandAsync(["GET", key], cancellationToken);
            if (result.ValueKind is JsonValueKind.Null or JsonValueKind.Undefined) return null;
            var json = result.GetString();
            return string.IsNullOrWhiteSpace(json) ? null : JsonSerializer.Deserialize<T>(json, _jsonOptions);
        }
        catch (Exception exception) when (IsRedisFailure(exception, cancellationToken))
        {
            _logger.LogWarning(exception, "Dynamic pricing cache GET failed for {Key}; falling back to PostgreSQL.", key);
            return null;
        }
    }

    public async Task SetAsync<T>(string key, T value, TimeSpan ttl, CancellationToken cancellationToken = default) where T : class
    {
        if (!IsConfigured()) return;
        try
        {
            var seconds = Math.Max(1, (long)Math.Ceiling(ttl.TotalSeconds));
            await SendCommandAsync(["SET", key, JsonSerializer.Serialize(value, _jsonOptions), "EX", seconds], cancellationToken);
        }
        catch (Exception exception) when (IsRedisFailure(exception, cancellationToken))
        {
            _logger.LogWarning(exception, "Dynamic pricing cache SET failed for {Key}; calculation result remains valid.", key);
        }
    }

    public async Task RemoveAsync(IEnumerable<string> keys, CancellationToken cancellationToken = default)
    {
        if (!IsConfigured()) return;
        var distinctKeys = keys.Where(x => !string.IsNullOrWhiteSpace(x)).Distinct().ToArray();
        if (distinctKeys.Length == 0) return;
        try
        {
            var command = new object[distinctKeys.Length + 1];
            command[0] = "DEL";
            Array.Copy(distinctKeys, 0, command, 1, distinctKeys.Length);
            await SendCommandAsync(command, cancellationToken);
        }
        catch (Exception exception) when (IsRedisFailure(exception, cancellationToken))
        {
            _logger.LogWarning(exception, "Dynamic pricing cache invalidation failed.");
        }
    }

    public async Task RemoveByPrefixAsync(string prefix, CancellationToken cancellationToken = default)
    {
        if (!IsConfigured() || string.IsNullOrWhiteSpace(prefix)) return;
        try
        {
            var cursor = "0";
            do
            {
                var result = await SendCommandAsync(["SCAN", cursor, "MATCH", $"{prefix}*", "COUNT", 500], cancellationToken);
                if (result.ValueKind != JsonValueKind.Array || result.GetArrayLength() < 2) return;
                cursor = result[0].GetString() ?? "0";
                var keys = result[1].EnumerateArray()
                    .Where(x => x.ValueKind == JsonValueKind.String)
                    .Select(x => x.GetString()!)
                    .ToArray();
                await RemoveAsync(keys, cancellationToken);
            } while (cursor != "0");
        }
        catch (Exception exception) when (IsRedisFailure(exception, cancellationToken))
        {
            _logger.LogWarning(exception, "Dynamic pricing prefix invalidation failed for {Prefix}.", prefix);
        }
    }

    private bool IsConfigured()
        => !string.IsNullOrWhiteSpace(_configuration["UPSTASH_REDIS_REST_URL"])
            && !string.IsNullOrWhiteSpace(_configuration["UPSTASH_REDIS_REST_TOKEN"]);

    private async Task<JsonElement> SendCommandAsync(object[] command, CancellationToken cancellationToken)
    {
        var url = _configuration["UPSTASH_REDIS_REST_URL"]!;
        var token = _configuration["UPSTASH_REDIS_REST_TOKEN"]!;
        using var request = new HttpRequestMessage(HttpMethod.Post, url.TrimEnd('/'))
        {
            Content = JsonContent.Create(command),
        };
        request.Headers.Authorization = new AuthenticationHeaderValue("Bearer", token);
        using var response = await _httpClientFactory.CreateClient(HttpClientName).SendAsync(request, cancellationToken);
        response.EnsureSuccessStatusCode();
        using var payload = await JsonDocument.ParseAsync(await response.Content.ReadAsStreamAsync(cancellationToken), cancellationToken: cancellationToken);
        if (!payload.RootElement.TryGetProperty("result", out var result))
            throw new JsonException("Upstash Redis response does not contain a result.");
        return result.Clone();
    }

    private static bool IsRedisFailure(Exception exception, CancellationToken cancellationToken)
        => exception is HttpRequestException or JsonException or InvalidOperationException
            || exception is TaskCanceledException && !cancellationToken.IsCancellationRequested;
}
