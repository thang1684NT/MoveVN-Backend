using MongoDB.Driver;
using MoveVN.Application.Modules.Withdrawals.Interfaces;
using MoveVN.Domain.Documents;
using MoveVN.Infrastructure.Persistence.Mongo;
using MoveVN.Infrastructure.Persistence;

namespace MoveVN.Infrastructure.Services;

public class WithdrawalAuditLogService : IWithdrawalAuditLogService
{
    private readonly MongoDbContext _context;
    private readonly AppDbContext _sql;

    public WithdrawalAuditLogService(MongoDbContext context, AppDbContext sql)
    {
        _context = context;
        _sql = sql;
    }

    public async Task LogAsync(
        long withdrawalId,
        long actorId,
        string actorName,
        string actorRole,
        string action,
        string? oldStatus,
        string? newStatus,
        string? note = null,
        CancellationToken ct = default)
    {
        var doc = new WithdrawalAuditLogDocument
        {
            WithdrawalId = withdrawalId,
            ActorId = actorId,
            ActorName = actorName,
            ActorRole = actorRole,
            Action = action,
            OldStatus = oldStatus,
            NewStatus = newStatus,
            Note = note,
            Timestamp = DateTime.UtcNow
        };

        _sql.Enqueue(new AuditLogDocument { ActorId = actorId, ActorName = actorName, ActorRole = actorRole,
            Action = action.StartsWith("Withdrawal.") ? action : $"Withdrawal.{action}", EntityType = "WithdrawalRequest", EntityId = withdrawalId,
            OldValue = oldStatus, NewValue = System.Text.Json.JsonSerializer.Serialize(new { Status = newStatus, Note = note }) });
        await _sql.SaveChangesAsync(ct);
    }

    public async Task<List<WithdrawalAuditLogItem>> GetByWithdrawalIdAsync(long withdrawalId, int limit = 50, CancellationToken ct = default)
    {
        var filter = Builders<WithdrawalAuditLogDocument>.Filter.Eq(x => x.WithdrawalId, withdrawalId);
        var sort = Builders<WithdrawalAuditLogDocument>.Sort.Descending(x => x.Timestamp);

        var docs = await _context.WithdrawalAuditLogs
            .Find(filter)
            .Sort(sort)
            .Limit(limit)
            .ToListAsync(ct);

        var canonical = await _context.AuditLogs.Find(d => d.EntityType == "WithdrawalRequest" && d.EntityId == withdrawalId && d.Source != null)
            .SortByDescending(d => d.Timestamp).ThenByDescending(d => d.Id).Limit(Math.Clamp(limit, 1, 200)).ToListAsync(ct);
        return docs.Select(d => new WithdrawalAuditLogItem
        {
            WithdrawalId = d.WithdrawalId,
            ActorId = d.ActorId,
            ActorName = d.ActorName,
            ActorRole = d.ActorRole,
            Action = d.Action,
            OldStatus = d.OldStatus,
            NewStatus = d.NewStatus,
            Note = d.Note,
            Timestamp = d.Timestamp
        }).Concat(canonical.Select(d => new WithdrawalAuditLogItem {
            WithdrawalId = withdrawalId, ActorId = d.ActorId ?? 0, ActorName = d.ActorName ?? "Hệ thống", ActorRole = d.ActorRole,
            Action = d.Action.StartsWith("Withdrawal.") ? d.Action[11..] : d.Action,
            OldStatus = AuditHistoryValues.Read(d.OldValue, "Status"), NewStatus = AuditHistoryValues.Read(d.NewValue, "Status"),
            Note = AuditHistoryValues.Read(d.NewValue, "Note"), Timestamp = d.Timestamp,
        })).OrderByDescending(i => i.Timestamp).Take(Math.Clamp(limit, 1, 200)).ToList();
    }
}
