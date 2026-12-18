using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Storage;
using MoveVN.Application.Modules.SupportQuality;
using MoveVN.Domain.Entities;
using MoveVN.Infrastructure.Persistence;

namespace MoveVN.Infrastructure.Services.SupportQuality;

public sealed class SupportQualityTracker(AppDbContext db, TimeProvider clock) : ISupportQualityTracker
{
    private DateTime Now => clock.GetUtcNow().UtcDateTime;
    public async Task<ISupportQualityLease> BeginAsync(long ticketId, CancellationToken ct)
    {
        var transaction = db.Database.CurrentTransaction is null ? await db.Database.BeginTransactionAsync(ct) : null;
        try
        {
            // Serialize human responses, reopen actions, feedback and worker enrollment per ticket.
            if (db.Database.IsNpgsql())
                await db.Database.ExecuteSqlInterpolatedAsync($"SELECT id FROM \"SupportTickets\" WHERE id = {ticketId} FOR UPDATE", ct);
            return new Lease(transaction);
        }
        catch { if (transaction is not null) await transaction.DisposeAsync(); throw; }
    }
    public async Task CreatedAsync(SupportTicket ticket, CancellationToken ct)
    {
        if (await db.SupportSlaCycles.AnyAsync(x => x.TicketId == ticket.Id, ct)) return;
        await NewCycleAsync(ticket, 1, ticket.CreatedAt, false, ct);
    }
    private async Task<SupportSlaCycle?> NewCycleAsync(SupportTicket ticket, int number, DateTime start, bool reopening, CancellationToken ct)
    {
        var policy = await db.SupportSlaPolicies.AsNoTracking().SingleOrDefaultAsync(x => x.Priority == ticket.Priority, ct);
        if (policy is null || !reopening && ticket.CreatedAt < policy.ActivatedAt) return null;
        if (!policy.Enabled && (!reopening || !await db.SupportSlaCycles.AnyAsync(x => x.TicketId == ticket.Id, ct))) return null;
        var cycle = new SupportSlaCycle { TicketId = ticket.Id, Number = number, Priority = ticket.Priority,
            StartedAt = start, ResponseDueAt = start.AddMinutes(policy.ResponseMinutes),
            ResolutionDueAt = start.AddMinutes(policy.ResolutionMinutes), WarningMinutes = policy.WarningMinutes,
            ResolvedAt = SupportQualityRules.Closed(ticket.Status) ? ticket.ResolvedAt : null };
        db.SupportSlaCycles.Add(cycle);
        return cycle;
    }
    private async Task<SupportSlaCycle?> CurrentAsync(long id, CancellationToken ct)
        => db.SupportSlaCycles.Local.Where(x => x.TicketId == id).OrderByDescending(x => x.Number).FirstOrDefault()
            ?? await db.SupportSlaCycles.Where(x => x.TicketId == id).OrderByDescending(x => x.Number).FirstOrDefaultAsync(ct);
    public async Task HumanResponseAsync(SupportTicket ticket, long senderId, CancellationToken ct)
    {
        await CreatedAsync(ticket, ct);
        var cycle = await CurrentAsync(ticket.Id, ct);
        if (cycle is null || cycle.FirstResponseAt is not null || cycle.ResolvedAt is not null) return;
        cycle.FirstResponseAt = Now;
        cycle.FirstResponderId = senderId;
    }
    public async Task StatusAsync(SupportTicket ticket, string previousStatus, long staffId, CancellationToken ct)
    {
        var current = await CurrentAsync(ticket.Id, ct);
        if (SupportQualityRules.Closed(previousStatus) && !SupportQualityRules.Closed(ticket.Status))
            await NewCycleAsync(ticket, (current?.Number ?? 0) + 1, Now, true, ct);
        else
        {
            await CreatedAsync(ticket, ct);
            current = await CurrentAsync(ticket.Id, ct);
            if (current is not null && !SupportQualityRules.Closed(previousStatus) && SupportQualityRules.Closed(ticket.Status))
            { current.ResolvedAt = ticket.ResolvedAt ?? Now; current.ResolvedBy = staffId; }
        }
    }
    private sealed class Lease(IDbContextTransaction? transaction) : ISupportQualityLease
    {
        public async Task CommitAsync(CancellationToken ct)
        {
            if (transaction is null) return;
            await transaction.CommitAsync(ct);
            await transaction.DisposeAsync();
            transaction = null;
        }
        public async ValueTask DisposeAsync() { if (transaction is not null) await transaction.DisposeAsync(); }
    }
}
