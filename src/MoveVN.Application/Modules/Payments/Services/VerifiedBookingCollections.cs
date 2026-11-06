using MoveVN.Domain.Entities;
using MoveVN.Domain.Enums;

namespace MoveVN.Application.Modules.Payments.Services;

/// <summary>
/// Derives the verified, reconciled collection backing a booking from stored
/// payments (D5/D6 groundwork, read-only).
/// Only gateway-confirmed booking payments count (deposit, contract-extension
/// top-up and the remaining-balance collection): Pending, Expired, Cancelled and
/// Failed payments are ignored, and links that were never paid contribute
/// nothing. Per-payment net is clamped at zero so corrupt over-refunded rows
/// cannot create negative collection.
/// </summary>
public static class VerifiedBookingCollections
{
    public static decimal NetVerified(IEnumerable<Payment> payments, long bookingId)
    {
        var net = 0m;
        foreach (var payment in payments)
        {
            if (payment.BookingId != bookingId)
                continue;
            if (payment.Type != "BookingDeposit"
                && payment.Type != PaymentService.BookingDepositTopUpType
                && payment.Type != PaymentService.BookingBalanceType)
                continue;
            if (payment.Status != PaymentStatus.Paid
                && payment.Status != PaymentStatus.PartiallyRefunded)
                continue;
            net += Math.Max(payment.Amount - payment.RefundedAmount, 0m);
        }
        return net;
    }
}
