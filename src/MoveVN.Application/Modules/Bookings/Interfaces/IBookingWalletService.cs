using MoveVN.Application.Modules.Bookings.DTOs;
using MoveVN.Domain.Entities;

namespace MoveVN.Application.Modules.Bookings.Interfaces;

public interface IBookingWalletService
{
    Task<decimal> GetPaidDepositAmountAsync(long bookingId, CancellationToken ct = default);

    Task<decimal> GetUserWalletBalanceAsync(long userId, CancellationToken ct = default);

    BookingCancellationQuote BuildCancellationQuote(Booking booking, decimal paidDeposit, DateTime now);

    BookingCancellationQuote BuildContractOverdueQuote(Booking booking, decimal paidDeposit, DateTime now, string? policyMessage = null);

    Task ReleaseCompletedEscrowAsync(
        Booking booking,
        DateTime settledAt,
        CancellationToken ct = default);

    Task ApplyCancellationWalletSettlementAsync(
        Booking booking,
        BookingCancellationQuote quote,
        DateTime cancelledAt,
        CancellationToken ct = default,
        string cancellationSource = "Customer");

    Task<decimal> CreditPlatformFeeToAdminAsync(
        Booking booking,
        DateTime completedAt,
        CancellationToken ct,
        decimal? amountOverride = null,
        string? note = null);

    Task AutoPayoutToOwnerAsync(Booking booking, decimal ownerAmount, CancellationToken ct = default);

    Task<decimal> TransferBetweenUsersAsync(
        Booking booking,
        decimal amount,
        long payerUserId,
        long payeeUserId,
        string transactionType,
        string idempotencyKey,
        string note,
        DateTime occurredAt,
        CancellationToken ct = default);

    Task<decimal> TryCollectUnpaidSurchargesAsync(Booking booking, DateTime now, CancellationToken ct = default);
}
