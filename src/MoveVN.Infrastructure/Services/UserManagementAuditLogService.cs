using MongoDB.Driver;
using MoveVN.Application.Modules.UserManagementAuditLog.Interfaces;
using MoveVN.Domain.Documents;
using MoveVN.Infrastructure.Persistence.Mongo;
using MoveVN.Infrastructure.Persistence;

namespace MoveVN.Infrastructure.Services;

public class UserManagementAuditLogService : IUserManagementAuditLogService
{
    private readonly MongoDbContext _context;
    private readonly AppDbContext _sql;

    public UserManagementAuditLogService(MongoDbContext context, AppDbContext sql)
    {
        _context = context;
        _sql = sql;
    }

    public async Task LogAsync(long actorId, string actorName, string actorRole, string action,
                                long targetUserId, string targetUserName,
                                string? oldValue = null, string? newValue = null,
                                string? ipAddress = null, CancellationToken ct = default)
    {
        var doc = new UserManagementAuditLogDocument
        {
            ActorId = actorId,
            ActorName = actorName,
            ActorRole = actorRole,
            Action = action,
            TargetUserId = targetUserId,
            TargetUserName = targetUserName,
            OldValue = oldValue,
            NewValue = newValue,
            IpAddress = ipAddress,
            Timestamp = DateTime.UtcNow
        };

        _sql.Enqueue(new AuditLogDocument { ActorId = actorId, ActorName = actorName, ActorRole = actorRole,
            Action = action, EntityType = "User", EntityId = targetUserId, OldValue = oldValue, NewValue = newValue,
            IpAddress = ipAddress, Source = "UserManagement" });
        await _sql.SaveChangesAsync(ct);
    }

    public async Task<List<UserManagementAuditLogItem>> GetByTargetUserIdAsync(long targetUserId, int limit = 50, CancellationToken ct = default)
    {
        var filter = Builders<UserManagementAuditLogDocument>.Filter.Eq(x => x.TargetUserId, targetUserId);
        var sort = Builders<UserManagementAuditLogDocument>.Sort.Descending(x => x.Timestamp);

        var docs = await _context.UserManagementAuditLogs
            .Find(filter)
            .Sort(sort)
            .Limit(limit)
            .ToListAsync(ct);

        var canonical = await _context.AuditLogs.Find(d => d.EntityType == "User" && d.EntityId == targetUserId && d.Source == "UserManagement")
            .SortByDescending(d => d.Timestamp).ThenByDescending(d => d.Id).Limit(Math.Clamp(limit, 1, 200)).ToListAsync(ct);
        return docs.Select(d => new UserManagementAuditLogItem
        {
            ActorName = d.ActorName,
            ActorRole = d.ActorRole,
            Action = d.Action,
            OldValue = d.OldValue,
            NewValue = d.NewValue,
            IpAddress = d.IpAddress,
            Timestamp = d.Timestamp
        }).Concat(canonical.Select(d => new UserManagementAuditLogItem {
            ActorName = d.ActorName ?? "", ActorRole = d.ActorRole, Action = d.Action, OldValue = d.OldValue,
            NewValue = d.NewValue, IpAddress = d.IpAddress, Timestamp = d.Timestamp,
        })).OrderByDescending(i => i.Timestamp).Take(Math.Clamp(limit, 1, 200)).ToList();
    }
}
