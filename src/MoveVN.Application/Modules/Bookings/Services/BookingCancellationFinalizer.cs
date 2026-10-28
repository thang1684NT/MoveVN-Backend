using MoveVN.Application.Modules.Bookings.Interfaces;
using MoveVN.Application.Modules.Promotions.Services;

namespace MoveVN.Application.Modules.Bookings.Services;

/// <summary>
/// Single exit point for voucher accounting when a booking is cancelled or
/// rejected, whatever the cause (API cancel/reject, payment overlap, auto-cancel
/// jobs, contract overdue, owner no-show).
///
/// A cancellation MUST do both things, in this order:
///   1. return the voucher quota (history-preserving, idempotent), and
///   2. reverse the sponsor obligation/budget reservation for the booking.
/// Splitting them (as older call sites did) silently leaks platform sponsorship
/// budget on every cancellation that forgot step 2. Both steps are idempotent,
/// so a retried cancellation is safe.
/// </summary>
public static class BookingCancellationFinalizer
{
    public static async Task FinalizeAsync(
        IBookingRepository bookingRepository,
        ISponsorReversalService? sponsorReversal,
        long bookingId,
        string reason,
        CancellationToken cancellationToken = default)
    {
        await bookingRepository.ReturnPromotionUsageAsync(bookingId, cancellationToken);

        if (sponsorReversal is not null)
        {
            await sponsorReversal.ReverseForCancellationAsync(bookingId, reason, cancellationToken);
        }
    }
}
