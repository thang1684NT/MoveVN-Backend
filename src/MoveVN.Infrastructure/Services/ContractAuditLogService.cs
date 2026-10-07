using MongoDB.Driver;
using MoveVN.Application.Interfaces;
using MoveVN.Application.Modules.Auth.Interfaces;
using MoveVN.Application.Modules.Contracts.Interfaces;
using MoveVN.Domain.Documents;
using MoveVN.Infrastructure.Persistence.Mongo;

namespace MoveVN.Infrastructure.Services;

public class ContractAuditLogService : IContractAuditLogService
{
    private readonly MongoDbContext _context;
    private readonly IUserRepository _userRepo;

    public ContractAuditLogService(MongoDbContext context, IUserRepository userRepo)
    {
        _context = context;
        _userRepo = userRepo;
    }

    public async Task LogAsync(
        long contractId,
        long? actorId,
        string actorName,
        string actorRole,
        string action,
        string? oldStatus,
        string? newStatus,
        string? note = null,
        CancellationToken ct = default)
    {
        var doc = new ContractAuditLogDocument
        {
            ContractId = contractId,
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
            await _context.ContractAuditLogs.InsertOneAsync(doc, cancellationToken: ct);
        }
        catch
        {
            // silently fail - logging should never break the main operation
        }
    }

    public async Task<List<ContractAuditLogItem>> GetByContractIdAsync(long contractId, int limit = 100, CancellationToken ct = default)
    {
        var filter = Builders<ContractAuditLogDocument>.Filter.Eq(x => x.ContractId, contractId);
        var sort = Builders<ContractAuditLogDocument>.Sort.Descending(x => x.Timestamp);

        var docs = await _context.ContractAuditLogs
            .Find(filter)
            .Sort(sort)
            .Limit(Math.Clamp(limit, 1, 200))
            .ToListAsync(ct);

        var items = docs.Select(d => new ContractAuditLogItem
        {
            ContractId = d.ContractId,
            ActorId = d.ActorId,
            ActorName = d.ActorName,
            ActorRole = d.ActorRole,
            Action = d.Action,
            OldStatus = d.OldStatus,
            NewStatus = d.NewStatus,
            Note = d.Note,
            Timestamp = d.Timestamp,
        }).ToList();

        // Enrich missing actor names (e.g. logs written before the name was stored).
        var missingIds = items
            .Where(i => string.IsNullOrWhiteSpace(i.ActorName) && i.ActorId.HasValue)
            .Select(i => i.ActorId!.Value)
            .Distinct()
            .ToList();
        if (missingIds.Count != 0)
        {
            foreach (var actorId in missingIds)
            {
                var user = await _userRepo.GetByIdAsync(actorId, ct);
                var name = user?.FullName;
                if (string.IsNullOrWhiteSpace(name))
                    continue;
                foreach (var item in items.Where(i => i.ActorId == actorId))
                    item.ActorName = name;
            }
        }

        return items;
    }
}
