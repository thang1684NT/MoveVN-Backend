using System.Net.Http.Headers;
using System.Net.Http.Json;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using Microsoft.EntityFrameworkCore;
using MongoDB.Driver;
using MoveVN.Application.Modules.Notifications.Services;
using MoveVN.Domain.Documents;
using MoveVN.Infrastructure.Persistence;
using MoveVN.Infrastructure.Persistence.Mongo;

namespace MoveVN.Api.Services;

// Discover committed SQL notifications, so a failed booking transaction cannot send a push.
// Mongo delivery IDs deduplicate scans and leases allow multiple API instances to share work.
public sealed class BookingPushBackgroundService(
    IServiceScopeFactory scopes, IHttpClientFactory clients, IConfiguration config,
    ILogger<BookingPushBackgroundService> logger) : BackgroundService
{
    protected override async Task ExecuteAsync(CancellationToken stoppingToken)
    {
        if (!config.GetValue("Push:Enabled", false)) return;
        while (!stoppingToken.IsCancellationRequested)
        {
            try
            {
                using var scope = scopes.CreateScope();
                var db = scope.ServiceProvider.GetRequiredService<AppDbContext>();
                var mongo = scope.ServiceProvider.GetRequiredService<MongoDbContext>();
                await DiscoverAsync(db, mongo, stoppingToken);
                for (var i = 0; i < 100; i++)
                {
                    var now = DateTime.UtcNow;
                    var job = await mongo.PushDeliveries.FindOneAndUpdateAsync(
                        Builders<PushDeliveryDocument>.Filter.Where(x => (x.Status == "pending" || x.Status == "receipt") && x.NextAttemptAt <= now
                            && (x.LeaseUntil == null || x.LeaseUntil < now)),
                        Builders<PushDeliveryDocument>.Update.Set(x => x.LeaseUntil, now.AddMinutes(2)),
                        new FindOneAndUpdateOptions<PushDeliveryDocument> { ReturnDocument = ReturnDocument.After }, stoppingToken);
                    if (job is null) break;
                    await DeliverAsync(db, mongo, job, stoppingToken);
                }
            }
            catch (OperationCanceledException) when (stoppingToken.IsCancellationRequested) { break; }
            catch (Exception ex) { logger.LogWarning(ex, "Booking push scan failed; retrying on next scan"); }
            try { await Task.Delay(TimeSpan.FromSeconds(10), stoppingToken); }
            catch (OperationCanceledException) when (stoppingToken.IsCancellationRequested) { break; }
        }
    }

    private static async Task DiscoverAsync(AppDbContext db, MongoDbContext mongo, CancellationToken ct)
    {
        var since = DateTime.UtcNow.AddDays(-1);
        long cursor = 0;
        while (true)
        {
            var batch = await db.Notifications.AsNoTracking()
                .Where(x => x.Id > cursor && x.CreatedAt >= since && !x.IsRead &&
                    (x.Channel == "InApp" || x.Channel == "Both") && x.Type.StartsWith("Booking"))
                .OrderBy(x => x.Id).Take(100).ToListAsync(ct);
            if (batch.Count == 0) return;
            foreach (var notification in batch)
            {
                var userId = notification.UserId.ToString(System.Globalization.CultureInfo.InvariantCulture);
                var devices = await mongo.PushTokens.Find(x => x.UserId == userId && x.IsActive && x.CreatedAt <= notification.CreatedAt).ToListAsync(ct);
                foreach (var token in devices.Select(x => x.FcmToken).Distinct().Where(IsExpoToken))
                {
                    var id = DeliveryId(notification.Id, token);
                    await mongo.PushDeliveries.UpdateOneAsync(x => x.Id == id,
                        Builders<PushDeliveryDocument>.Update
                            .SetOnInsert(x => x.NotificationId, notification.Id).SetOnInsert(x => x.UserId, userId)
                            .SetOnInsert(x => x.Token, token).SetOnInsert(x => x.Status, "pending")
                            .SetOnInsert(x => x.Attempts, 0).SetOnInsert(x => x.NextAttemptAt, DateTime.UtcNow)
                            .SetOnInsert(x => x.ExpiresAt, DateTime.UtcNow.AddDays(7)),
                        new UpdateOptions { IsUpsert = true }, ct);
                }
            }
            cursor = batch[^1].Id;
        }
    }

    public static bool IsExpoToken(string token) => System.Text.RegularExpressions.Regex.IsMatch(token,
        @"^(ExponentPushToken|ExpoPushToken)\[[A-Za-z0-9_-]+\]$", System.Text.RegularExpressions.RegexOptions.CultureInvariant);

    public static string DeliveryId(long notificationId, string token) =>
        Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes($"{notificationId}:{token}")));

    private async Task DeliverAsync(AppDbContext db, MongoDbContext mongo, PushDeliveryDocument job, CancellationToken ct)
    {
        try
        {
            var devices = await mongo.PushTokens.Find(x => x.UserId == job.UserId && x.FcmToken == job.Token && x.IsActive).ToListAsync(ct);
            var sessions = devices.Select(x => x.SessionId).Where(x => !string.IsNullOrWhiteSpace(x)).ToArray();
            if (!long.TryParse(job.UserId, out var owner) || !await db.RefreshTokens.AnyAsync(x => x.UserId == owner && sessions.Contains(x.SessionId) && x.RevokedAt == null && x.ExpiresAt > DateTime.UtcNow, ct))
            { await FinishAsync(mongo, job, "skipped", "Device unregistered", ct); return; }
            var notification = await db.Notifications.AsNoTracking().SingleOrDefaultAsync(x => x.Id == job.NotificationId, ct);
            if (notification is null || !await db.Users.AnyAsync(x => x.Id == notification.UserId && x.Status == "Active", ct))
            { await FinishAsync(mongo, job, "skipped", "Notification or active account missing", ct); return; }
            if (job.ReceiptId is null && (notification.IsRead || notification.CreatedAt < DateTime.UtcNow.AddDays(-1)))
            { await FinishAsync(mongo, job, "skipped", "Already read or expired", ct); return; }

            using var client = clients.CreateClient();
            client.Timeout = TimeSpan.FromSeconds(20);
            var accessToken = config["Push:ExpoAccessToken"];
            if (!string.IsNullOrWhiteSpace(accessToken)) client.DefaultRequestHeaders.Authorization = new AuthenticationHeaderValue("Bearer", accessToken);
            var checkingReceipt = job.ReceiptId is not null;
            HttpResponseMessage response;
            if (checkingReceipt)
                response = await client.PostAsJsonAsync("https://exp.host/--/api/v2/push/getReceipts", new { ids = new[] { job.ReceiptId } }, ct);
            else
            {
                var text = NotificationVietnameseText.Present(notification.Type, notification.Title, notification.Body);
                response = await client.PostAsJsonAsync("https://exp.host/--/api/v2/push/send", new {
                    to = job.Token, title = text.Title, body = text.Body, sound = "default", priority = "high",
                    channelId = "bookings", ttl = 86400,
                    data = new { notificationId = notification.Id, userId = job.UserId, dataJson = notification.DataJson }
                }, ct);
            }
            using (response)
            {
                response.EnsureSuccessStatusCode();
                using var json = JsonDocument.Parse(await response.Content.ReadAsStringAsync(ct));
                if (!json.RootElement.TryGetProperty("data", out var data)) throw new InvalidOperationException("Expo response missing data");
                JsonElement ticket;
                if (checkingReceipt)
                {
                    if (!data.TryGetProperty(job.ReceiptId!, out ticket)) throw new InvalidOperationException("Push receipt not ready");
                }
                else ticket = data.ValueKind == JsonValueKind.Array ? data[0] : data;
                if (ticket.GetProperty("status").GetString() == "ok")
                {
                    if (checkingReceipt) await FinishAsync(mongo, job, "sent", null, ct);
                    else
                    {
                        job.ReceiptId = ticket.GetProperty("id").GetString() ?? throw new InvalidOperationException("Push ticket missing receipt ID");
                        await mongo.PushDeliveries.UpdateOneAsync(x => x.Id == job.Id,
                            Builders<PushDeliveryDocument>.Update.Set(x => x.Status, "receipt").Set(x => x.ReceiptId, job.ReceiptId)
                                .Set(x => x.Attempts, 0).Set(x => x.LeaseUntil, null).Set(x => x.NextAttemptAt, DateTime.UtcNow.AddMinutes(15)), cancellationToken: ct);
                    }
                    return;
                }
                var error = ticket.TryGetProperty("details", out var details) && details.TryGetProperty("error", out var code) ? code.GetString() : "ExpoRejected";
                if (error == "DeviceNotRegistered")
                {
                    await mongo.PushTokens.UpdateManyAsync(x => x.FcmToken == job.Token,
                        Builders<PushTokenDocument>.Update.Set(x => x.IsActive, false), cancellationToken: ct);
                    await FinishAsync(mongo, job, "failed", error, ct);
                    return;
                }
                if (error is "MessageTooBig" or "MismatchSenderId" or "InvalidCredentials")
                { await FinishAsync(mongo, job, "failed", error, ct); logger.LogWarning("Booking push rejected: {Code}", error); return; }
                throw new InvalidOperationException(error);
            }
        }
        catch (OperationCanceledException) when (ct.IsCancellationRequested) { throw; }
        catch (Exception ex)
        {
            var attempts = job.Attempts + 1;
            logger.LogWarning("Booking push {NotificationId} attempt {Attempt} failed ({ErrorType})", job.NotificationId, attempts, ex.GetType().Name);
            // Keep tokens and provider response bodies out of logs and persisted errors.
            await mongo.PushDeliveries.UpdateOneAsync(x => x.Id == job.Id,
                Builders<PushDeliveryDocument>.Update.Set(x => x.Attempts, attempts).Set(x => x.LeaseUntil, null)
                    .Set(x => x.Status, attempts >= 5 ? "failed" : job.Status)
                    .Set(x => x.Error, ex.GetType().Name).Set(x => x.NextAttemptAt, DateTime.UtcNow.AddSeconds(30 * Math.Pow(2, attempts))), cancellationToken: ct);
        }
    }

    private static Task FinishAsync(MongoDbContext mongo, PushDeliveryDocument job, string status, string? error, CancellationToken ct) =>
        mongo.PushDeliveries.UpdateOneAsync(x => x.Id == job.Id,
            Builders<PushDeliveryDocument>.Update.Set(x => x.Status, status).Set(x => x.Error, error).Set(x => x.LeaseUntil, null), cancellationToken: ct);
}
