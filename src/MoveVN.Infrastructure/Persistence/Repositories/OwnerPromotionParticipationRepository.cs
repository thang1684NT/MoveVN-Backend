using Microsoft.EntityFrameworkCore;
using MoveVN.Application.Modules.Promotions.Interfaces;
using MoveVN.Domain.Entities;
using MoveVN.Infrastructure.Persistence;

namespace MoveVN.Infrastructure.Persistence.Repositories;

public class OwnerPromotionParticipationRepository : IOwnerPromotionParticipationRepository
{
    private readonly AppDbContext _ctx;

    public OwnerPromotionParticipationRepository(AppDbContext ctx)
    {
        _ctx = ctx;
    }

    public async Task<OwnerPromotionParticipation?> GetAsync(
        long promotionId, long ownerId, CancellationToken ct = default)
        => await _ctx.OwnerPromotionParticipations
            .FirstOrDefaultAsync(p => p.PromotionId == promotionId && p.OwnerId == ownerId, ct);

    public async Task<List<OwnerPromotionParticipation>> GetByPromotionsAsync(
        IEnumerable<long> promotionIds, long ownerId, CancellationToken ct = default)
    {
        var ids = promotionIds.Distinct().ToArray();
        if (ids.Length == 0)
            return [];

        return await _ctx.OwnerPromotionParticipations
            .Where(p => p.OwnerId == ownerId && ids.Contains(p.PromotionId))
            .ToListAsync(ct);
    }

    public async Task<Dictionary<long, PromotionParticipationCounts>> GetCountsAsync(
        IEnumerable<long> promotionIds, CancellationToken ct = default)
    {
        var ids = promotionIds.Distinct().ToArray();
        if (ids.Length == 0)
            return new Dictionary<long, PromotionParticipationCounts>();

        var groups = await _ctx.OwnerPromotionParticipations
            .Where(p => ids.Contains(p.PromotionId))
            .GroupBy(p => new { p.PromotionId, p.Status })
            .Select(g => new { g.Key.PromotionId, g.Key.Status, Count = g.Count() })
            .ToListAsync(ct);

        return groups
            .GroupBy(g => g.PromotionId)
            .ToDictionary(
                g => g.Key,
                g => new PromotionParticipationCounts(
                    g.Where(x => x.Status == OwnerPromotionParticipationStatuses.Accepted).Sum(x => x.Count),
                    g.Where(x => x.Status == OwnerPromotionParticipationStatuses.Rejected).Sum(x => x.Count),
                    g.Where(x => x.Status == OwnerPromotionParticipationStatuses.Withdrawn).Sum(x => x.Count)));
    }

    public async Task<int> CountLiveUsagesForOwnerAsync(
        long promotionId, long ownerId, CancellationToken ct = default)
        => await (
                from usage in _ctx.PromotionUsages
                join booking in _ctx.Bookings on usage.BookingId equals booking.Id
                where usage.PromotionId == promotionId
                    && !usage.IsReleased
                    && booking.OwnerId == ownerId
                select usage.Id)
            .CountAsync(ct);

    public async Task<OwnerPromotionParticipation> UpsertAsync(
        long promotionId,
        long ownerId,
        string status,
        DateTime now,
        CancellationToken ct = default)
    {
        var acceptedAt = status == OwnerPromotionParticipationStatuses.Accepted ? now : (DateTime?)null;
        var rejectedAt = status == OwnerPromotionParticipationStatuses.Rejected ? now : (DateTime?)null;
        var withdrawnAt = status == OwnerPromotionParticipationStatuses.Withdrawn ? now : (DateTime?)null;

        if (_ctx.Database.IsRelational())
        {
            await _ctx.Database.ExecuteSqlInterpolatedAsync($"""
                INSERT INTO "OwnerPromotionParticipations"
                    ("promotion_id", "owner_id", "status", "accepted_at", "rejected_at", "withdrawn_at", "created_at", "updated_at", "version")
                VALUES
                    ({promotionId}, {ownerId}, {status}, {acceptedAt}, {rejectedAt}, {withdrawnAt}, {now}, {now}, 1)
                ON CONFLICT ("promotion_id", "owner_id") DO UPDATE SET
                    "status" = EXCLUDED."status",
                    "accepted_at" = EXCLUDED."accepted_at",
                    "rejected_at" = EXCLUDED."rejected_at",
                    "withdrawn_at" = EXCLUDED."withdrawn_at",
                    "updated_at" = EXCLUDED."updated_at",
                    "version" = "OwnerPromotionParticipations"."version" + 1
                """, ct);
        }
        else
        {
            // In-memory provider: no ON CONFLICT support.
            var existing = await GetAsync(promotionId, ownerId, ct);
            if (existing is null)
            {
                existing = new OwnerPromotionParticipation
                {
                    PromotionId = promotionId,
                    OwnerId = ownerId,
                    Status = status,
                    AcceptedAt = acceptedAt,
                    RejectedAt = rejectedAt,
                    WithdrawnAt = withdrawnAt,
                    CreatedAt = now,
                    UpdatedAt = now,
                    Version = 1,
                };
                await _ctx.OwnerPromotionParticipations.AddAsync(existing, ct);
            }
            else
            {
                existing.Status = status;
                existing.AcceptedAt = acceptedAt;
                existing.RejectedAt = rejectedAt;
                existing.WithdrawnAt = withdrawnAt;
                existing.UpdatedAt = now;
                existing.Version++;
            }

            await _ctx.SaveChangesAsync(ct);
        }

        // Raw SQL bypasses the change tracker; detach any stale tracked copy before
        // reading the authoritative row back inside the same transaction.
        foreach (var entry in _ctx.ChangeTracker.Entries<OwnerPromotionParticipation>()
                     .Where(e => e.Entity.PromotionId == promotionId && e.Entity.OwnerId == ownerId)
                     .ToList())
        {
            entry.State = EntityState.Detached;
        }

        return await GetAsync(promotionId, ownerId, ct)
            ?? throw new InvalidOperationException("Participation upsert did not persist a row.");
    }
}
