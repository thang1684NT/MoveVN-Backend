using MoveVN.Application.Modules.Bookings.DTOs;
using MoveVN.Application.Modules.Bookings.Interfaces;
using MoveVN.Domain.Entities;

namespace MoveVN.Tests;

internal sealed class FakeDisputeBookingWalletService : IBookingWalletService
{
    public Task<decimal> GetPaidDepositAmountAsync(long bookingId, CancellationToken ct = default) => throw new NotImplementedException();
    public BookingCancellationQuote BuildCancellationQuote(Booking booking, decimal paidDeposit, DateTime now) => throw new NotImplementedException();
    public BookingCancellationQuote BuildContractOverdueQuote(Booking booking, decimal paidDeposit, DateTime now) => throw new NotImplementedException();
    public Task ReleaseCompletedEscrowAsync(Booking booking, decimal completedDisputePayouts, decimal completedDepositRefunds, DateTime settledAt, CancellationToken ct = default, decimal lateReturnFee = 0m) => throw new NotImplementedException();
    public Task ApplyCancellationWalletSettlementAsync(Booking booking, BookingCancellationQuote quote, DateTime cancelledAt, CancellationToken ct = default, string cancellationSource = "Customer") => throw new NotImplementedException();
    public Task<decimal> CreditPlatformFeeToAdminAsync(Booking booking, DateTime completedAt, CancellationToken ct, decimal? amountOverride = null, string? note = null) => throw new NotImplementedException();
    public Task AutoPayoutToOwnerAsync(Booking booking, decimal ownerAmount, CancellationToken ct = default) => throw new NotImplementedException();
    public Task<decimal> RefundDepositToCustomerAsync(Booking booking, decimal completedDisputePayouts, decimal completedDepositRefunds, DateTime completedAt, CancellationToken ct = default) => Task.FromResult(0m);
    public Task<decimal> CreditDisputePayoutAsync(Booking booking, Dispute dispute, DateTime completedAt, CancellationToken ct = default) => Task.FromResult(dispute.PlatformSettledAmount);
}
