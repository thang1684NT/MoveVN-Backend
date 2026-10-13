using MongoDB.Driver;
using MoveVN.Application.Interfaces;
using MoveVN.Application.Modules.Auth.Interfaces;
using MoveVN.Application.Modules.Contracts.Interfaces;
using MoveVN.Domain.Documents;
using MoveVN.Infrastructure.Persistence.Mongo;
using MoveVN.Infrastructure.Persistence;
using Microsoft.EntityFrameworkCore;

namespace MoveVN.Infrastructure.Services;

public class ContractAuditLogService : IContractAuditLogService
{
    private readonly MongoDbContext _context;
    private readonly IUserRepository _userRepo;
    private readonly AppDbContext _sql;

    public ContractAuditLogService(MongoDbContext context, IUserRepository userRepo, AppDbContext sql)
    {
        _context = context;
        _userRepo = userRepo;
        _sql = sql;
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

        var name = !string.IsNullOrWhiteSpace(actorName) ? actorName : actorId.HasValue ? (await _userRepo.GetByIdAsync(actorId.Value, ct))?.FullName : null;
        var contract = await _sql.Contracts.AsNoTracking().Where(c => c.Id == contractId).Select(c => new { c.BookingId, c.ContractNumber, c.Version }).FirstOrDefaultAsync(ct);
        _sql.Enqueue(new AuditLogDocument { ActorId = actorId, ActorName = name, ActorRole = actorRole,
            Action = action, EntityType = "Contract", EntityId = contractId, OldValue = oldStatus,
            NewValue = System.Text.Json.JsonSerializer.Serialize(new { Status = newStatus, Note = note, contract?.BookingId, contract?.ContractNumber, contract?.Version }) });
        await _sql.SaveChangesAsync(ct);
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

        var canonical = await _context.AuditLogs.Find(d => d.EntityType == "Contract" && d.EntityId == contractId && d.Source != null)
            .SortByDescending(d => d.Timestamp).ThenByDescending(d => d.Id).Limit(Math.Clamp(limit, 1, 200)).ToListAsync(ct);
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
        }).Concat(canonical.Select(d => new ContractAuditLogItem {
            ContractId = contractId, ActorId = d.ActorId, ActorName = d.ActorName ?? "", ActorRole = d.ActorRole, Action = d.Action,
            OldStatus = AuditHistoryValues.Read(d.OldValue, "Status"), NewStatus = AuditHistoryValues.Read(d.NewValue, "Status"),
            Note = AuditHistoryValues.Read(d.NewValue, "Note"), Timestamp = d.Timestamp,
        })).OrderByDescending(i => i.Timestamp).Take(Math.Clamp(limit, 1, 200)).ToList();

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
