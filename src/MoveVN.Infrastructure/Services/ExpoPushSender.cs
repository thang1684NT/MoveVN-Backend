using System.Net.Http.Headers;
using System.Net.Http.Json;
using System.Text;
using System.Text.Json;
using Microsoft.Extensions.Configuration;
using MoveVN.Application.Modules.Notifications.Interfaces;
using MoveVN.Application.Modules.Notifications.Services;
using MoveVN.Domain.Entities;

namespace MoveVN.Infrastructure.Services;

public sealed class ExpoPushSender(IHttpClientFactory clients, IConfiguration config) : IRemotePushSender
{
    // Keep the existing native channel ID so upgrades preserve the user's settings.
    public const string ChannelId = "bookings";

    public async Task<RemotePushResult> SendAsync(string token, Notification notification, CancellationToken ct)
    {
        if (!RemotePushService.IsExpoToken(token)) return new(false, Error: "DeviceNotRegistered");
        var text = NotificationVietnameseText.Present(notification.Type, notification.Title, notification.Body);
        // Expo/APNs payloads are limited to 4 KiB. Full content is fetched from the authenticated inbox.
        var dataJson = notification.DataJson is { } value && Encoding.UTF8.GetByteCount(value) <= 768 ? value : null;
        using var client = CreateClient();
        var data = new Dictionary<string, object?>
        {
            ["notificationId"] = notification.Id, ["userId"] = notification.UserId.ToString(System.Globalization.CultureInfo.InvariantCulture), ["dataJson"] = dataJson
        };
        var payload = new Dictionary<string, object?>
        {
            ["to"] = token, ["title"] = Limit(text.Title, 100), ["body"] = Limit(text.Body, 350), ["sound"] = "default",
            ["priority"] = "high", ["channelId"] = ChannelId, ["ttl"] = 86400, ["data"] = data
        };
        var json = JsonSerializer.Serialize(payload);
        if (Encoding.UTF8.GetByteCount(json) > 4000)
        {
            data.Remove("dataJson");
            json = JsonSerializer.Serialize(payload);
        }
        while (Encoding.UTF8.GetByteCount(json) > 4000)
        {
            var body = (string)payload["body"]!;
            payload["body"] = Limit(body, Math.Max(0, body.EnumerateRunes().Count() / 2));
            json = JsonSerializer.Serialize(payload);
        }
        using var response = await client.PostAsync("https://exp.host/--/api/v2/push/send", new StringContent(json, Encoding.UTF8, "application/json"), ct);
        return await ReadResultAsync(response, null, ct);
    }

    public async Task<RemotePushResult> GetReceiptAsync(string receiptId, CancellationToken ct)
    {
        using var client = CreateClient();
        using var response = await client.PostAsJsonAsync("https://exp.host/--/api/v2/push/getReceipts", new { ids = new[] { receiptId } }, ct);
        return await ReadResultAsync(response, receiptId, ct);
    }

    private HttpClient CreateClient()
    {
        var client = clients.CreateClient();
        client.Timeout = TimeSpan.FromSeconds(20);
        if (!string.IsNullOrWhiteSpace(config["Push:ExpoAccessToken"]))
            client.DefaultRequestHeaders.Authorization = new AuthenticationHeaderValue("Bearer", config["Push:ExpoAccessToken"]);
        return client;
    }

    private static async Task<RemotePushResult> ReadResultAsync(HttpResponseMessage response, string? receiptId, CancellationToken ct)
    {
        response.EnsureSuccessStatusCode();
        using var json = JsonDocument.Parse(await response.Content.ReadAsStringAsync(ct));
        if (!json.RootElement.TryGetProperty("data", out var data)) return new(false, Error: "MissingData");
        JsonElement ticket;
        if (receiptId is not null)
        {
            if (!data.TryGetProperty(receiptId, out ticket)) return new(false, Error: "ReceiptNotReady");
        }
        else ticket = data.ValueKind == JsonValueKind.Array ? data[0] : data;
        if (ticket.TryGetProperty("status", out var status) && status.GetString() == "ok")
            return new(true, receiptId is null && ticket.TryGetProperty("id", out var id) ? id.GetString() : receiptId);
        var error = ticket.TryGetProperty("details", out var details) && details.TryGetProperty("error", out var code) ? code.GetString() : "ExpoRejected";
        return new(false, Error: error);
    }

    private static string Limit(string value, int maxRunes) => string.Concat(value.EnumerateRunes().Take(maxRunes).Select(x => x.ToString()));
}
