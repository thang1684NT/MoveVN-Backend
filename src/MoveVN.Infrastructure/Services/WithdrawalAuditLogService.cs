using MongoDB.Driver;
using MoveVN.Application.Modules.Withdrawals.Interfaces;
using MoveVN.Domain.Documents;
using MoveVN.Infrastructure.Persistence.Mongo;

namespace MoveVN.Infrastructure.Services;

public class WithdrawalAuditLogService : IWithdrawalAuditLogService
{
    private readonly MongoDbContext _context;

    public WithdrawalAuditLogService(MongoDbContext context)
    {
        _context = context;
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

        try
        {
            await _context.WithdrawalAuditLogs.InsertOneAsync(doc, cancellationToken: ct);
        }
        catch
        {
            // silently fail - logging should never break the main operation
        }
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
        }).ToList();
    }
}
