using System.Net.Http.Headers;
using System.Net.Http.Json;
using System.Text.Json;
using Microsoft.Extensions.Configuration;
using MoveVN.Application.Common.Interfaces;
using MoveVN.Infrastructure.Caching;

namespace MoveVN.Infrastructure.Services;

public sealed class RedisVehicleDocumentVerificationReceiptStore : IVehicleDocumentVerificationReceiptStore
{
    private const int ReceiptLifetimeSeconds = 10 * 60;
    private readonly IEncryptionService? _encryption;
    private readonly IConfiguration _configuration;
    private readonly IHttpClientFactory _httpClientFactory;

    public RedisVehicleDocumentVerificationReceiptStore(IConfiguration configuration, IHttpClientFactory httpClientFactory, IEncryptionService? encryption = null)
    {
        _configuration = configuration;
        _encryption = encryption;
        _httpClientFactory = httpClientFactory;
    }

    public async Task<string> CreateAsync(VehicleDocumentVerificationReceipt receipt, CancellationToken cancellationToken = default)
    {
        var verificationId = Guid.NewGuid().ToString("N");
        receipt.ExpiresAt = DateTime.UtcNow.AddSeconds(ReceiptLifetimeSeconds);
        var value = JsonSerializer.Serialize(receipt);
        value = _encryption?.ProtectDocument(value) ?? value;
        var result = await SendCommandAsync(
            ["SET", RedisKeys.VehicleDocumentVerificationReceipt(verificationId), value, "EX", ReceiptLifetimeSeconds, "NX"],
            cancellationToken);
        if (result.ValueKind != JsonValueKind.String || result.GetString() != "OK")
            throw new InvalidOperationException("Vehicle document verification receipt could not be saved.");
        return verificationId;
    }

    public Task<VehicleDocumentVerificationReceipt?> GetAsync(string verificationId, CancellationToken cancellationToken = default)
        => ReadAsync("GET", verificationId, cancellationToken);

    public Task<VehicleDocumentVerificationReceipt?> ConsumeAsync(string verificationId, CancellationToken cancellationToken = default)
        => ReadAsync("GETDEL", verificationId, cancellationToken);

    private async Task<VehicleDocumentVerificationReceipt?> ReadAsync(string command, string verificationId, CancellationToken cancellationToken)
    {
        if (!Guid.TryParseExact(verificationId, "N", out _))
            return null;

        var result = await SendCommandAsync([command, RedisKeys.VehicleDocumentVerificationReceipt(verificationId)], cancellationToken);
        return result.ValueKind == JsonValueKind.String
            ? JsonSerializer.Deserialize<VehicleDocumentVerificationReceipt>(_encryption?.Decrypt(result.GetString()) ?? result.GetString()!)
            : null;
    }

    private async Task<JsonElement> SendCommandAsync(object[] command, CancellationToken cancellationToken)
    {
        var restUrl = _configuration["UPSTASH_REDIS_REST_URL"];
        var restToken = _configuration["UPSTASH_REDIS_REST_TOKEN"];
        if (string.IsNullOrWhiteSpace(restUrl) || string.IsNullOrWhiteSpace(restToken))
            throw new InvalidOperationException("Upstash Redis is not configured for vehicle verification receipts.");

        using var request = new HttpRequestMessage(HttpMethod.Post, restUrl.TrimEnd('/'))
        {
            Content = JsonContent.Create(command)
        };
        request.Headers.Authorization = new AuthenticationHeaderValue("Bearer", restToken);

        var client = _httpClientFactory.CreateClient("UpstashRedis");
        using var response = await client.SendAsync(request, cancellationToken);
        response.EnsureSuccessStatusCode();
        using var payload = await JsonDocument.ParseAsync(
            await response.Content.ReadAsStreamAsync(cancellationToken), cancellationToken: cancellationToken);
        if (!payload.RootElement.TryGetProperty("result", out var result))
            throw new JsonException("Upstash Redis response does not contain a result.");
        return result.Clone();
    }
}
