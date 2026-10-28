using MoveVN.Domain.Entities;

namespace MoveVN.Application.Modules.Promotions.Interfaces;

/// <summary>
/// Atomic sponsor budget ledger (P1). All mutations run on the caller's DbContext so
/// they join the caller's transaction (reserve + obligation insert commit or roll back
/// together). Not a payment: it only tracks committed/held budget units.
/// </summary>
public interface ISponsorBudgetRepository
{
    /// <summary>
    /// Atomically reserves <paramref name="amount"/> from the period budget. Uses a
    /// conditional UPDATE on the period counter row (row-lock) so concurrent callers
    /// serialize and can never overshoot <paramref name="budgetTotal"/>. A non-positive
    /// budget is invalid and is rejected (never treated as unlimited). Idempotent by
    /// <paramref name="idempotencyKey"/>. Returns false when the period budget would
    /// be exceeded or the configuration is invalid.
    /// </summary>
    Task<bool> TryReserveAsync(
        string periodKey,
        decimal budgetTotal,
        decimal amount,
        long promotionId,
        long bookingId,
        string idempotencyKey,
        CancellationToken ct = default);

    /// <summary>Releases a held reservation once (idempotent). Returns true if budget was freed.</summary>
    Task<bool> ReleaseAsync(string idempotencyKey, CancellationToken ct = default);

    /// <summary>Releases every held reservation of a booking (idempotent, cancellation-safe).</summary>
    Task<int> ReleaseByBookingAsync(long bookingId, CancellationToken ct = default);

    /// <summary>Marks a booking's held reservation as settled (idempotent).</summary>
    Task<int> CommitByBookingAsync(long bookingId, CancellationToken ct = default);

    Task<decimal> GetCommittedAsync(string periodKey, CancellationToken ct = default);
    Task<decimal> GetBudgetTotalAsync(string periodKey, CancellationToken ct = default);
    Task<SponsorBudgetReservation?> GetReservationByKeyAsync(string idempotencyKey, CancellationToken ct = default);
    Task<List<SponsorBudgetReservation>> GetReservationsByBookingAsync(long bookingId, CancellationToken ct = default);
}
