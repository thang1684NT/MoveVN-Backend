using Microsoft.EntityFrameworkCore;
using MoveVN.Application.Modules.AuditLogs.Interfaces;
using MoveVN.Infrastructure.Persistence;

namespace MoveVN.Infrastructure.Services;

public sealed class AuditDeliveryMonitor(AppDbContext db) : IAuditDeliveryMonitor
{
    public async Task<int> GetPendingCountAsync(CancellationToken ct)
    {
        var queued = await db.AuditOutboxEvents.CountAsync(e => e.DeliveredAt == null, ct);
        var legacy = await db.AuditLogs.CountAsync(l => !db.AuditOutboxEvents.Any(e => e.LegacyAuditId == l.Id), ct);
        return checked(queued + legacy);
    }
}
