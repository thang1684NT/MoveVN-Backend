using MoveVN.Domain.Entities;

namespace MoveVN.Application.Modules.Promotions.Interfaces;

public sealed record PromotionParticipationCounts(int Accepted, int Rejected, int Withdrawn);

public interface IOwnerPromotionParticipationRepository
{
    Task<OwnerPromotionParticipation?> GetAsync(long promotionId, long ownerId, CancellationToken ct = default);

    Task<List<OwnerPromotionParticipation>> GetByPromotionsAsync(
        IEnumerable<long> promotionIds, long ownerId, CancellationToken ct = default);

    Task<Dictionary<long, PromotionParticipationCounts>> GetCountsAsync(
        IEnumerable<long> promotionIds, CancellationToken ct = default);

    /// <summary>
    /// Live (not released) voucher usages on bookings whose vehicle belongs to
    /// <paramref name="ownerId"/>. Used to keep an owner in a campaign once real
    /// money/obligations have been recorded, so withdrawal cannot rewrite history.
    /// </summary>
    Task<int> CountLiveUsagesForOwnerAsync(long promotionId, long ownerId, CancellationToken ct = default);

    /// <summary>
    /// Concurrency-safe upsert keyed by (promotion_id, owner_id). Relational
    /// providers use INSERT ... ON CONFLICT so simultaneous opt-in requests never
    /// create duplicate rows.
    /// </summary>
    Task<OwnerPromotionParticipation> UpsertAsync(
        long promotionId,
        long ownerId,
        string status,
        DateTime now,
        CancellationToken ct = default);
}
