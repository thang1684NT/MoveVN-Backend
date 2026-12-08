using MoveVN.Application.Modules.Bookings.DTOs;
using MoveVN.Application.Modules.Bookings.Interfaces;
using MoveVN.Domain.Entities;

namespace MoveVN.Tests;

internal sealed class FakeDisputeBookingWalletService : IBookingWalletService
{
    public decimal PayerWalletBalance { get; set; }
    public int SurchargeCollectionCalls { get; private set; }
    public int EscrowReleaseCalls { get; private set; }
    public int TransferCalls { get; private set; }
    public int BalanceReadCalls { get; private set; }
    public bool ForceTransferFailure { get; set; }
    public Dictionary<string, decimal> TransfersByKey { get; } = new();
    public HashSet<string> CompletedTransferKeys { get; } = [];

    public Task<decimal> GetPaidDepositAmountAsync(long bookingId, CancellationToken ct = default) => throw new NotImplementedException();
    public Task<decimal> GetOutstandingBalanceAsync(Booking booking, CancellationToken ct = default) => Task.FromResult(0m);
    public Task<decimal> GetUserWalletBalanceAsync(long userId, CancellationToken ct = default)
    {
        BalanceReadCalls++;
        return Task.FromResult(PayerWalletBalance);
    }
    public BookingCancellationQuote BuildCancellationQuote(Booking booking, decimal paidDeposit, DateTime now) => throw new NotImplementedException();
    public BookingCancellationQuote BuildContractOverdueQuote(Booking booking, decimal paidDeposit, DateTime now, string? policyMessage = null) => throw new NotImplementedException();
    public BookingCancellationQuote BuildAutoCancellationQuote(Booking booking, decimal paidDeposit, DateTime now, bool customerFault, bool ownerFault, bool pickupDelayed) => throw new NotImplementedException();
    public Task ReleaseCompletedEscrowAsync(Booking booking, DateTime settledAt, CancellationToken ct = default)
    {
        EscrowReleaseCalls++;
        return Task.CompletedTask;
    }
    public Task ApplyCancellationWalletSettlementAsync(Booking booking, BookingCancellationQuote quote, DateTime cancelledAt, CancellationToken ct = default, string cancellationSource = "Customer") => throw new NotImplementedException();
    public Task<decimal> CreditPlatformFeeToAdminAsync(Booking booking, DateTime completedAt, CancellationToken ct, decimal? amountOverride = null, string? note = null) => throw new NotImplementedException();
    public Task<bool> TrySettlePlatformFeeAsync(Booking booking, DateTime settledAt, CancellationToken ct = default) => Task.FromResult(true);
    public Task<int> CollectPendingPlatformFeesAsync(int batchSize, CancellationToken ct = default) => Task.FromResult(0);
    public Task AutoPayoutToOwnerAsync(Booking booking, decimal ownerAmount, CancellationToken ct = default) => throw new NotImplementedException();
    public Task<decimal> TryCollectUnpaidSurchargesAsync(Booking booking, DateTime now, CancellationToken ct = default)
    {
        SurchargeCollectionCalls++;
        return Task.FromResult(0m);
    }

    public Task<decimal> TransferBetweenUsersAsync(
        Booking booking,
        decimal amount,
        long payerUserId,
        long payeeUserId,
        string transactionType,
        string idempotencyKey,
        string note,
        DateTime occurredAt,
        CancellationToken ct = default)
    {
        TransferCalls++;
        if (CompletedTransferKeys.Contains(idempotencyKey))
        {
            return Task.FromResult(0m);
        }
        if (ForceTransferFailure)
        {
            ForceTransferFailure = false;
            TransfersByKey[idempotencyKey] = 0m;
            return Task.FromResult(0m);
        }
        var requested = Math.Max(amount, 0m);
        var transferred = PayerWalletBalance >= requested ? requested : 0m;
        TransfersByKey[idempotencyKey] = transferred;
        if (transferred > 0m)
        {
            // Idempotency: lần chạy lại sau khi đã chuyển đủ sẽ trả 0.
            PayerWalletBalance -= transferred;
            CompletedTransferKeys.Add(idempotencyKey);
        }
        return Task.FromResult(transferred);
    }
}
