using System.Globalization;
using Microsoft.EntityFrameworkCore;
using MongoDB.Driver;
using MoveVN.Application.Modules.Notifications.Interfaces;
using MoveVN.Domain.Documents;
using MoveVN.Domain.Entities;
using MoveVN.Infrastructure.Persistence.Mongo;

namespace MoveVN.Infrastructure.Persistence.Repositories;

public sealed class RemotePushRepository(AppDbContext db, MongoDbContext mongo) : IRemotePushRepository
{
    public Task<string?> GetSessionAsync(long userId, string? accessTokenJti, CancellationToken ct) =>
        string.IsNullOrWhiteSpace(accessTokenJti) ? Task.FromResult<string?>(null) : db.RefreshTokens.AsNoTracking()
            .Where(x => x.UserId == userId && x.AccessTokenJti == accessTokenJti && x.RevokedAt == null && x.ExpiresAt > DateTime.UtcNow)
            .Select(x => x.SessionId).FirstOrDefaultAsync(ct);

    public async Task RegisterAsync(long userId, string sessionId, string deviceId, string token, string platform, CancellationToken ct)
    {
        var owner = userId.ToString(CultureInfo.InvariantCulture);
        await mongo.PushTokens.UpdateManyAsync(x => (x.DeviceId == deviceId || x.FcmToken == token) && x.UserId != owner,
            Builders<PushTokenDocument>.Update.Set(x => x.IsActive, false), cancellationToken: ct);
        var now = DateTime.UtcNow;
        await mongo.PushTokens.UpdateOneAsync(x => x.UserId == owner && x.DeviceId == deviceId,
            Builders<PushTokenDocument>.Update.Set(x => x.FcmToken, token).Set(x => x.Platform, platform)
                .Set(x => x.SessionId, sessionId).Set(x => x.IsActive, true).Set(x => x.LastUsedAt, now)
                .SetOnInsert(x => x.UserId, owner).SetOnInsert(x => x.DeviceId, deviceId).SetOnInsert(x => x.CreatedAt, now),
            new UpdateOptions { IsUpsert = true }, ct);
    }

    public async Task UnregisterAsync(long userId, string deviceId, CancellationToken ct) =>
        await mongo.PushTokens.UpdateManyAsync(x => x.UserId == userId.ToString(CultureInfo.InvariantCulture) && x.DeviceId == deviceId,
            Builders<PushTokenDocument>.Update.Set(x => x.IsActive, false), cancellationToken: ct);

    public async Task<IReadOnlyList<Notification>> GetCandidatesAsync(long afterId, DateTime since, CancellationToken ct) =>
        await db.Notifications.AsNoTracking().Where(x => x.Id > afterId && x.CreatedAt >= since && !x.IsRead &&
            (x.Channel == "InApp" || x.Channel == "Both"))
            .OrderBy(x => x.Id).Take(100).ToListAsync(ct);

    public async Task<IReadOnlyList<string>> GetTokensAsync(Notification notification, CancellationToken ct)
    {
        var owner = notification.UserId.ToString(CultureInfo.InvariantCulture);
        return await mongo.PushTokens.Find(x => x.UserId == owner && x.IsActive && x.CreatedAt <= notification.CreatedAt)
            .Project(x => x.FcmToken).ToListAsync(ct);
    }

    public async Task EnqueueAsync(PushDeliveryDocument job, CancellationToken ct) =>
        await mongo.PushDeliveries.UpdateOneAsync(x => x.Id == job.Id,
            Builders<PushDeliveryDocument>.Update.SetOnInsert(x => x.NotificationId, job.NotificationId)
                .SetOnInsert(x => x.UserId, job.UserId).SetOnInsert(x => x.Token, job.Token).SetOnInsert(x => x.Status, job.Status)
                .SetOnInsert(x => x.Attempts, 0).SetOnInsert(x => x.NextAttemptAt, job.NextAttemptAt).SetOnInsert(x => x.ExpiresAt, job.ExpiresAt),
            new UpdateOptions { IsUpsert = true }, ct);

    public async Task<PushDeliveryDocument?> LeaseAsync(DateTime now, CancellationToken ct) =>
        await mongo.PushDeliveries.FindOneAndUpdateAsync(
            Builders<PushDeliveryDocument>.Filter.Where(x => (x.Status == "pending" || x.Status == "receipt") && x.NextAttemptAt <= now &&
                x.ExpiresAt > now && (x.LeaseUntil == null || x.LeaseUntil < now)),
            Builders<PushDeliveryDocument>.Update.Set(x => x.LeaseUntil, now.AddMinutes(2)),
            new FindOneAndUpdateOptions<PushDeliveryDocument> { ReturnDocument = ReturnDocument.After }, ct);

    public async Task<Notification?> GetDeliverableAsync(PushDeliveryDocument job, CancellationToken ct)
    {
        if (!long.TryParse(job.UserId, out var owner)) return null;
        var devices = await mongo.PushTokens.Find(x => x.UserId == job.UserId && x.FcmToken == job.Token && x.IsActive).ToListAsync(ct);
        var sessions = devices.Select(x => x.SessionId).Where(x => !string.IsNullOrWhiteSpace(x)).ToArray();
        if (!await db.RefreshTokens.AnyAsync(x => x.UserId == owner && sessions.Contains(x.SessionId) && x.RevokedAt == null && x.ExpiresAt > DateTime.UtcNow, ct)) return null;
        if (!await db.Users.AnyAsync(x => x.Id == owner && x.Status == "Active", ct)) return null;
        return await db.Notifications.AsNoTracking().SingleOrDefaultAsync(x => x.Id == job.NotificationId && x.UserId == owner && !x.IsRead &&
            x.CreatedAt >= DateTime.UtcNow.AddDays(-1) && (x.Channel == "InApp" || x.Channel == "Both"), ct);
    }

    public async Task DeactivateTokenAsync(string token, CancellationToken ct) =>
        await mongo.PushTokens.UpdateManyAsync(x => x.FcmToken == token,
            Builders<PushTokenDocument>.Update.Set(x => x.IsActive, false), cancellationToken: ct);

    public async Task SaveDeliveryAsync(PushDeliveryDocument job, CancellationToken ct) =>
        await mongo.PushDeliveries.UpdateOneAsync(x => x.Id == job.Id, Builders<PushDeliveryDocument>.Update
            .Set(x => x.Status, job.Status).Set(x => x.Attempts, job.Attempts).Set(x => x.ReceiptId, job.ReceiptId)
            .Set(x => x.NextAttemptAt, job.NextAttemptAt).Set(x => x.LeaseUntil, job.LeaseUntil).Set(x => x.Error, job.Error), cancellationToken: ct);
}
