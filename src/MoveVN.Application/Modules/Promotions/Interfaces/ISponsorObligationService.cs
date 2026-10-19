using MoveVN.Domain.Entities;

namespace MoveVN.Application.Modules.Promotions.Interfaces;

public interface ISponsorObligationService
{
    /// <summary>
    /// Records a Pending sponsorship undertaking. Moves NO money and calls NO
    /// wallet/payment provider. NOT invoked by any live booking flow yet —
    /// automatic recording awaits the approved D5 wiring decision.
    /// Idempotent per <paramref name="idempotencyKey"/> (friendly pre-check
    /// plus a UNIQUE database backstop).
    /// </summary>
    Task<SponsorObligation> RecordObligationAsync(
        long bookingId,
        long promotionId,
        string sponsorType,
        decimal discountAmount,
        decimal systemShare,
        string idempotencyKey,
        CancellationToken ct = default);

    Task<SponsorObligation?> GetByIdempotencyKeyAsync(string idempotencyKey, CancellationToken ct = default);

    /// <summary>
    /// Read-only per-booking statement separating attribution, recorded
    /// obligations and verified collection. Authorizes nothing.
    /// </summary>
    Task<DTOs.BookingSponsorStatement> GetBookingStatementAsync(long bookingId, CancellationToken ct = default);

    /// <summary>Read-only sponsor budget / feature-flag snapshot. Authorizes nothing.</summary>
    Task<DTOs.SponsorBudgetSnapshot> GetBudgetSnapshotAsync(CancellationToken ct = default);
}
