using MongoDB.Driver;
using MoveVN.Application.Modules.AuditLogs.Interfaces;
using MoveVN.Domain.Documents;
using MoveVN.Infrastructure.Persistence.Mongo;

namespace MoveVN.Infrastructure.Services;

public class MongoAuditLogService : IAuditLogService
{
    private readonly MongoDbContext _context;

    public MongoAuditLogService(MongoDbContext context)
    {
        _context = context;
    }

    public async Task LogAsync(long? actorId, string actorRole, string action,
                               string entityType, long? entityId,
                               object? oldValue = null, object? newValue = null,
                               string? ipAddress = null, CancellationToken ct = default)
    {
        var doc = new AuditLogDocument
        {
            ActorId = actorId,
            ActorRole = actorRole,
            Action = action,
            EntityType = entityType,
            EntityId = entityId,
            OldValue = oldValue is string text ? text : System.Text.Json.JsonSerializer.Serialize(oldValue),
            NewValue = newValue is string newText ? newText : System.Text.Json.JsonSerializer.Serialize(newValue),
            IpAddress = ipAddress,
            Timestamp = DateTime.UtcNow
        };

        try
        {
            await _context.AuditLogs.InsertOneAsync(doc, cancellationToken: ct);
        }
        catch
        {
            // silently fail - logging should never break the main operation
        }
    }

    public async Task<(List<AuditLogDocument> Items, int TotalCount)> GetPagedAsync(
        string? entityType, string? action, DateTime? from, DateTime? to,
        int page, int pageSize, CancellationToken ct = default)
    {
        // Giới hạn đọc tối đa mỗi nguồn để hợp nhất trong bộ nhớ (dữ liệu nhỏ, có TTL).
        const int readCap = 5000;

        var builder = Builders<AuditLogDocument>.Filter;
        var filter = builder.Empty;
        if (!string.IsNullOrWhiteSpace(entityType))
            filter &= builder.Eq(x => x.EntityType, entityType);
        if (!string.IsNullOrWhiteSpace(action))
            filter &= builder.Regex(x => x.Action, new MongoDB.Bson.BsonRegularExpression(action, "i"));
        if (from.HasValue)
            filter &= builder.Gte(x => x.Timestamp, from.Value);
        if (to.HasValue)
            filter &= builder.Lt(x => x.Timestamp, to.Value.AddDays(1));

        page = Math.Max(page, 1);
        pageSize = Math.Clamp(pageSize, 1, 100);

        var all = new List<AuditLogDocument>();

        var core = await _context.AuditLogs
            .Find(filter)
            .SortByDescending(x => x.Timestamp)
            .Limit(readCap)
            .ToListAsync(ct);
        all.AddRange(core);

        // Log quản lý người dùng nằm ở collection riêng — chuẩn hóa & hợp nhất vào kết quả.
        var includeUserLogs = string.IsNullOrWhiteSpace(entityType) || entityType == "User";
        if (includeUserLogs)
        {
            var umBuilder = Builders<UserManagementAuditLogDocument>.Filter;
            var umFilter = umBuilder.Empty;
            if (!string.IsNullOrWhiteSpace(action))
                umFilter &= umBuilder.Regex(x => x.Action, new MongoDB.Bson.BsonRegularExpression(action, "i"));
            if (from.HasValue)
                umFilter &= umBuilder.Gte(x => x.Timestamp, from.Value);
            if (to.HasValue)
                umFilter &= umBuilder.Lt(x => x.Timestamp, to.Value.AddDays(1));

            var userDocs = await _context.UserManagementAuditLogs
                .Find(umFilter)
                .SortByDescending(x => x.Timestamp)
                .Limit(readCap)
                .ToListAsync(ct);

            all.AddRange(userDocs.Select(d => new AuditLogDocument
            {
                Id = d.Id,
                ActorId = d.ActorId,
                ActorRole = d.ActorRole,
                Action = d.Action,
                EntityType = "User",
                EntityId = d.TargetUserId,
                OldValue = d.OldValue,
                NewValue = d.NewValue,
                IpAddress = d.IpAddress,
                Timestamp = d.Timestamp,
            }));
        }

        var ordered = all.OrderByDescending(x => x.Timestamp).ToList();
        var totalCount = ordered.Count;
        var items = ordered.Skip((page - 1) * pageSize).Take(pageSize).ToList();

        return (items, totalCount);
    }
}
