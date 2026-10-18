using MoveVN.Domain.Entities;

namespace MoveVN.Application.Modules.Promotions.Interfaces;

public sealed record FeeReceivableCollectionRequest(
    decimal Amount,
    string Method,
    long? ReferenceId,
    string IdempotencyKey,
    string? Note = null);

public sealed record FeeReceivableResult(
    BookingFeeReceivable? Receivable,
    bool Applied,
    string? Reason);

/// <summary>
/// Platform-fee shortfall owed by an OWNER (D3-A). This service only ever
/// records money that was actually received through a verified channel.
/// It never debits the owner wallet implicitly; wallet-based collection is an
/// explicit, admin-initiated action.
/// </summary>
public interface IFeeReceivableService
{
    /// <summary>
    /// Idempotently create the receivable for a booking when the escrow cannot
    /// cover the platform fee. Returns the existing record if one is present.
    /// </summary>
    Task<BookingFeeReceivable?> EnsureReceivableAsync(
        long bookingId, long ownerId, decimal amountDue, string idempotencyKey, CancellationToken ct = default);

    Task<BookingFeeReceivable?> GetByBookingAsync(long bookingId, CancellationToken ct = default);
    Task<bool> HasOutstandingAsync(long bookingId, CancellationToken ct = default);
    Task<List<BookingFeeReceivablePayment>> GetPaymentsAsync(long bookingId, CancellationToken ct = default);
    Task<decimal> GetOutstandingByOwnerAsync(long ownerId, CancellationToken ct = default);

    /// <summary>Record a verified collection (partial or full). Idempotent per request key.</summary>
    Task<FeeReceivableResult> RecordCollectionAsync(
        long bookingId, FeeReceivableCollectionRequest request, CancellationToken ct = default);

    /// <summary>Admin-only waiver. Requires reason + acting admin id; keeps full history.</summary>
    Task<FeeReceivableResult> WaiveAsync(
        long bookingId, decimal amount, string reason, long adminUserId, CancellationToken ct = default);
}
