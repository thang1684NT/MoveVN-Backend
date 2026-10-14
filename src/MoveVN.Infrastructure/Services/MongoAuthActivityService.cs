using Microsoft.EntityFrameworkCore;
using MongoDB.Driver;
using MoveVN.Application.Modules.AuditLogs.DTOs;
using MoveVN.Application.Modules.AuditLogs.Interfaces;
using MoveVN.Domain.Documents;
using MoveVN.Infrastructure.Persistence;
using MoveVN.Infrastructure.Persistence.Mongo;

namespace MoveVN.Infrastructure.Services;

public sealed class MongoAuthActivityService(MongoDbContext mongo, AppDbContext db) : IAuthActivityService
{
    public async Task<(List<AuthActivityItem> Items, int TotalCount)> GetPagedAsync(
        string? @event, long? userId, DateTime? from, DateTime? to, int page, int pageSize, CancellationToken ct = default)
    {
        page = Math.Max(1, page);
        pageSize = Math.Clamp(pageSize, 1, 100);
        var builder = Builders<UserActivityLogDocument>.Filter;
        var filter = builder.Empty;
        if (!string.IsNullOrWhiteSpace(@event)) filter &= builder.Eq(x => x.Event, @event);
        if (userId is > 0) filter &= builder.Eq(x => x.UserId, userId.Value.ToString());
        if (from.HasValue || to.HasValue)
        {
            var lower = from.HasValue ? Utc(from.Value) : (DateTime?)null;
            var upper = to.HasValue ? Utc(to.Value).AddDays(1) : (DateTime?)null;
            if (lower.HasValue && upper.HasValue) filter &= builder.Gte(x => x.Timestamp, lower.Value) & builder.Lt(x => x.Timestamp, upper.Value);
            else if (lower.HasValue) filter &= builder.Gte(x => x.Timestamp, lower.Value);
            else filter &= builder.Lt(x => x.Timestamp, upper!.Value);
        }

        var collection = mongo.UserActivityLogs;
        var total = checked((int)await collection.CountDocumentsAsync(filter, cancellationToken: ct));
        var docs = await collection.Find(filter).SortByDescending(x => x.Timestamp)
            .Skip((page - 1) * pageSize).Limit(pageSize).ToListAsync(ct);

        var ids = docs.Select(d => d.UserId).OfType<string>().Where(id => long.TryParse(id, out _)).Select(long.Parse).Distinct().ToArray();
        var names = ids.Length == 0 ? new Dictionary<long, string>()
            : await db.Users.AsNoTracking().Where(u => ids.Contains(u.Id))
                .ToDictionaryAsync(u => u.Id, u => u.FullName, ct);

        var items = docs.Select(d =>
        {
            var parsed = long.TryParse(d.UserId, out var uid) ? uid : (long?)null;
            return new AuthActivityItem(
                d.Id, parsed,
                parsed.HasValue ? names.GetValueOrDefault(parsed.Value) : null,
                d.Event, d.SessionId, d.IpAddress, d.DeviceType, d.Timestamp);
        }).ToList();
        return (items, total);
    }

    private static DateTime Utc(DateTime value) =>
        value.Kind == DateTimeKind.Unspecified ? new DateTimeOffset(value, TimeSpan.FromHours(7)).UtcDateTime : value.ToUniversalTime();
}
