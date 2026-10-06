using System.Text.Json;
using System.Net.Http.Headers;
using System.Net.Http.Json;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.Logging;
using MoveVN.Application.Common.Errors;
using MoveVN.Application.Common.Exceptions;
using MoveVN.Application.Interfaces;
using MoveVN.Application.Modules.Auth.DTOs;
using MoveVN.Application.Modules.Auth.Interfaces;
using MoveVN.Infrastructure.Caching;

namespace MoveVN.Infrastructure.Services;

public class RedisTokenSessionService : ITokenSessionService
{
    private const string HttpClientName = "UpstashRedis";
    private readonly IConfiguration _configuration;
    private readonly IHttpClientFactory _httpClientFactory;
    private readonly ILogger<RedisTokenSessionService> _logger;
    private readonly IRefreshTokenRepository _refreshTokenRepository;

    public RedisTokenSessionService(
        IConfiguration configuration,
        IHttpClientFactory httpClientFactory,
        ILogger<RedisTokenSessionService> logger,
        IRefreshTokenRepository refreshTokenRepository)
    {
        _configuration = configuration;
        _httpClientFactory = httpClientFactory;
        _logger = logger;
        _refreshTokenRepository = refreshTokenRepository;
    }

    public async Task StoreAsync(AuthUserResponse user, TokenResponse token, CancellationToken cancellationToken = default)
    {
        if (string.IsNullOrWhiteSpace(token.AccessTokenJti))
        {
            return;
        }

        // Redis chỉ là lớp tăng tốc: row refresh-token trong DB (kèm AccessTokenJti,
        // đã SaveChanges trước khi gọi tới đây) mới là source of truth.
        // Redis chết/thiếu config thì bỏ qua lặng lẽ + log — login vẫn thành công,
        // các check sau đó tự fallback sang DB.
        if (!IsConfigured())
        {
            return;
        }

        var ttl = token.AccessTokenExpiresAt - DateTime.UtcNow;
        if (ttl <= TimeSpan.Zero)
        {
            return;
        }

        var session = new AccessTokenSession
        {
            Jti = token.AccessTokenJti,
            UserId = user.UserId,
            Email = user.Email,
            Roles = user.Roles.ToArray(),
            ExpiresAt = token.AccessTokenExpiresAt,
            CreatedAt = DateTime.UtcNow
        };

        try
        {
            var ttlSeconds = Math.Max(1, (long)Math.Ceiling(ttl.TotalSeconds));
            await SendCommandAsync(
                [
                    "SET",
                    RedisKeys.Session(token.AccessTokenJti),
                    JsonSerializer.Serialize(session),
                    "EX",
                    ttlSeconds
                ],
                cancellationToken);
        }
        catch (Exception exception) when (IsUpstashFailure(exception, cancellationToken))
        {
            // Không throw: row DB đã persist là lưới an toàn, IsActiveAsync sẽ fallback sang DB.
            _logger.LogWarning(
                exception,
                "Upstash Redis is unavailable. Access token session was not cached; falling back to database-backed validation.");
        }
    }

    public async Task<bool> IsActiveAsync(string jti, CancellationToken cancellationToken = default)
    {
        // Đường nhanh (Redis khỏe): 0 query DB.
        if (IsConfigured())
        {
            try
            {
                var result = await SendCommandAsync(
                    ["EXISTS", RedisKeys.Session(jti)],
                    cancellationToken);

                if (result.ValueKind == JsonValueKind.Number && result.GetInt32() > 0)
                {
                    return true;
                }

                // Key không tồn tại: hoặc chưa từng lưu (Redis chết lúc login),
                // hoặc đã bị revoke/xóa. Rẽ sang DB để phân biệt — tránh 401 oan.
            }
            catch (Exception exception) when (IsUpstashFailure(exception, cancellationToken))
            {
                _logger.LogWarning(
                    exception,
                    "Upstash Redis is unavailable. Falling back to database-backed session validation.");
            }
        }

        return await IsActiveInDatabaseAsync(jti, cancellationToken);
    }

    public async Task RevokeAsync(string jti, CancellationToken cancellationToken = default)
    {
        if (string.IsNullOrWhiteSpace(jti))
        {
            return;
        }

        // Best-effort: việc đánh dấu RevokedAt trong DB do caller đảm nhiệm
        // (Logout/rotation/RevokeAll đều SaveChanges sau bước này),
        // nên DEL rớt cũng không tạo lỗ hổng — check sẽ đi đường DB.
        if (!IsConfigured())
        {
            return;
        }

        try
        {
            await SendCommandAsync(
                ["DEL", RedisKeys.Session(jti)],
                cancellationToken);
        }
        catch (Exception exception) when (IsUpstashFailure(exception, cancellationToken))
        {
            _logger.LogWarning(
                exception,
                "Upstash Redis is unavailable. Token session revoke was not cached; database RevokedAt remains the source of truth.");
        }
    }

    private async Task<bool> IsActiveInDatabaseAsync(string jti, CancellationToken cancellationToken)
    {
        // Fallback khi Redis miss/chết/thiếu config: tra row refresh-token theo JTI (có index).
        // Hạn access-token 60p vẫn do JWT exp lo; ở đây chỉ cần row tồn tại + chưa revoke + refresh chưa hết hạn.
        // Row AccessTokenJti null (token phát hành trước khi có cột này): không tra được → false, user login lại 1 lần.
        // Lỗi DB ở đây cho bubble lên thành 500 (fail-closed) thay vì 401 gây nhầm lẫn.
        var stored = await _refreshTokenRepository.GetByAccessTokenJtiAsync(jti, cancellationToken);

        return stored is not null
            && stored.RevokedAt is null
            && stored.ExpiresAt > DateTime.UtcNow;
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

    private sealed class AccessTokenSession
    {
        public string Jti { get; set; } = string.Empty;
        public long UserId { get; set; }
        public string Email { get; set; } = string.Empty;
        public string[] Roles { get; set; } = [];
        public DateTime ExpiresAt { get; set; }
        public DateTime CreatedAt { get; set; }
    }
}
