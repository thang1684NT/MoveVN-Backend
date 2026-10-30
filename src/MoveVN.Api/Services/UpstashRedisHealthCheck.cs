using System.Net.Http.Headers;
using System.Net.Http.Json;
using System.Text.Json;
using Microsoft.Extensions.Diagnostics.HealthChecks;

namespace MoveVN.Api.Services;

/// <summary>
/// Báo trạng thái Redis khoá phân tán. Redis sập KHÔNG làm API chết (lock fail-open),
/// nên trả Degraded thay vì Unhealthy để cảnh báo vận hành mà không gỡ instance khỏi LB.
/// </summary>
public sealed class UpstashRedisHealthCheck(IHttpClientFactory httpClientFactory, IConfiguration configuration) : IHealthCheck
{
    public async Task<HealthCheckResult> CheckHealthAsync(HealthCheckContext context, CancellationToken cancellationToken = default)
    {
        var restUrl = configuration["UPSTASH_REDIS_REST_URL"];
        var restToken = configuration["UPSTASH_REDIS_REST_TOKEN"];
        if (string.IsNullOrWhiteSpace(restUrl) || string.IsNullOrWhiteSpace(restToken))
        {
            return HealthCheckResult.Degraded("Redis lock is not configured; locking is fail-open.");
        }

        try
        {
            using var request = new HttpRequestMessage(HttpMethod.Post, restUrl.TrimEnd('/'))
            {
                Content = JsonContent.Create(new object[] { "PING" })
            };
            request.Headers.Authorization = new AuthenticationHeaderValue("Bearer", restToken);

            var client = httpClientFactory.CreateClient("UpstashRedis");
            using var response = await client.SendAsync(request, cancellationToken);
            response.EnsureSuccessStatusCode();

            using var payload = await JsonDocument.ParseAsync(
                await response.Content.ReadAsStreamAsync(cancellationToken),
                cancellationToken: cancellationToken);
            return payload.RootElement.TryGetProperty("result", out var result) && result.GetString() == "PONG"
                ? HealthCheckResult.Healthy()
                : HealthCheckResult.Degraded("Redis lock ping returned an unexpected payload.");
        }
        catch (Exception exception) when (exception is HttpRequestException or JsonException
            || exception is TaskCanceledException && !cancellationToken.IsCancellationRequested)
        {
            return HealthCheckResult.Degraded("Redis is unavailable; locking is fail-open.", exception);
        }
    }
}
