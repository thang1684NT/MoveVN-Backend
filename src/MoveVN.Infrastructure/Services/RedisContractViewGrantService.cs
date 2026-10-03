using System.Net.Http.Headers;
using System.Net.Http.Json;
using System.Text.Json;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.Logging;
using MoveVN.Application.Modules.Contracts.Interfaces;
using MoveVN.Infrastructure.Caching;

namespace MoveVN.Infrastructure.Services;

/// <summary>
/// Phiếu xem hợp đồng không cần OTP lặp lại trong một khoảng thời gian.
/// Sau khi verify-view-otp thành công, bên trong hợp đồng được xem/tải PDF
/// trực tiếp mà không phải nhập OTP mỗi lần; OTP chỉ bắt buộc trở lại khi
/// phiếu hết hạn. Nếu Redis không khả dụng, kiểm tra fail-closed để đảm bảo
/// không mở truy cập ngoài quy trình OTP.
/// </summary>
public class RedisContractViewGrantService : IContractViewGrantService
{
    private const string HttpClientName = "UpstashRedis";
    private static readonly TimeSpan GrantTtl = TimeSpan.FromHours(24);

    private readonly IConfiguration _configuration;
    private readonly IHttpClientFactory _httpClientFactory;
    private readonly ILogger<RedisContractViewGrantService> _logger;

    public RedisContractViewGrantService(
        IConfiguration configuration,
        IHttpClientFactory httpClientFactory,
        ILogger<RedisContractViewGrantService> logger)
    {
        _configuration = configuration;
        _httpClientFactory = httpClientFactory;
        _logger = logger;
    }

    public async Task GrantAsync(long userId, long contractId, CancellationToken cancellationToken = default)
    {
        if (!IsConfigured())
        {
            return;
        }

        try
        {
            var ttlSeconds = Math.Max(1, (long)Math.Ceiling(GrantTtl.TotalSeconds));
            await SendCommandAsync(
                [
                    "SET",
                    RedisKeys.ContractViewGrant(userId, contractId),
                    "1",
                    "EX",
                    ttlSeconds
                ],
                cancellationToken);
        }
        catch (Exception exception) when (IsUpstashFailure(exception, cancellationToken))
        {
            _logger.LogWarning(
                exception,
                "Upstash Redis is unavailable. Contract view grant was not cached.");
        }
    }

    public async Task<bool> HasAsync(long userId, long contractId, CancellationToken cancellationToken = default)
    {
        if (!IsConfigured())
        {
            return false;
        }

        try
        {
            var result = await SendCommandAsync(
                ["EXISTS", RedisKeys.ContractViewGrant(userId, contractId)],
                cancellationToken);

            return result.ValueKind == JsonValueKind.Number && result.GetInt32() > 0;
        }
        catch (Exception exception) when (IsUpstashFailure(exception, cancellationToken))
        {
            _logger.LogWarning(
                exception,
                "Upstash Redis is unavailable. Contract view grant check failed, falling back to OTP.");
            return false;
        }
    }

    private bool IsConfigured()
    {
        return !string.IsNullOrWhiteSpace(_configuration["UPSTASH_REDIS_REST_URL"])
            && !string.IsNullOrWhiteSpace(_configuration["UPSTASH_REDIS_REST_TOKEN"]);
    }

    private async Task<JsonElement> SendCommandAsync(
        object[] command,
        CancellationToken cancellationToken)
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

    private static bool IsUpstashFailure(
        Exception exception,
        CancellationToken cancellationToken)
    {
        return exception is HttpRequestException
            or JsonException
            or InvalidOperationException
            || exception is TaskCanceledException && !cancellationToken.IsCancellationRequested;
    }
}