using FluentAssertions;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Logging.Abstractions;
using MoveVN.Application.Common.Exceptions;
using MoveVN.Application.Common.Interfaces;
using MoveVN.Application.Interfaces;
using MoveVN.Application.Modules.Notifications.Interfaces;
using MoveVN.Application.Modules.Payments.DTOs;
using MoveVN.Application.Modules.Payments.Interfaces;
using MoveVN.Application.Modules.Payments.Services;
using MoveVN.Domain.Entities;
using MoveVN.Domain.Enums;
using MoveVN.Infrastructure.Persistence;
using MoveVN.Infrastructure.Persistence.Repositories;
using MoveVN.Infrastructure.Persistence.Repositories.Bookings;
using MoveVN.Infrastructure.Persistence.Repositories.Disputes;
using Xunit;

namespace MoveVN.Tests;

// Regression coverage for issue #2: the remainder of a booking must be
// collectable online (PayOS or wallet) and owner payout must follow actual
// verified collections instead of assuming a cash handover.
public partial class PaymentServiceWalletDepositTests
{
    private sealed class LinkPayOsService : IPayOsService
    {
        public List<CreatePaymentLinkInput> CreatedLinks { get; } = [];
        public List<long> CancelledOrderCodes { get; } = [];

        public Task<PaymentLinkResult> CreatePaymentLinkAsync(CreatePaymentLinkInput input)
        {
            CreatedLinks.Add(input);
            return Task.FromResult(new PaymentLinkResult
            {
                CheckoutUrl = "https://payos.test/checkout",
                QrCode = "qr-data",
                PaymentLinkId = "plink-balance",
                OrderCode = input.OrderCode,
            });
        }

        public Task<PaymentLinkInfo> GetPaymentLinkInfoAsync(long orderCode)
            => Task.FromResult(new PaymentLinkInfo { OrderCode = orderCode, Status = "PENDING" });
        public Task CancelPaymentLinkAsync(long orderCode, string reason)
        {
            CancelledOrderCodes.Add(orderCode);
            return Task.CompletedTask;
        }
        public Task<PayoutResult> CreatePayoutAsync(CreatePayoutInput input) => throw new NotImplementedException();
        public Task<PayoutInfo> GetPayoutInfoAsync(string payoutId) => throw new NotImplementedException();
        public Task<decimal> GetPayoutBalanceAsync() => throw new NotImplementedException();
        public bool VerifyWebhookSignature(string rawBody, string signature) => false;
    }

    private static (PaymentService Service, AppDbContext Ctx, LinkPayOsService PayOs) CreateLinkService(string dbName)
    {
        var ctx = CreateContext(dbName);
        var payOs = new LinkPayOsService();
        var service = new PaymentService(
            new PaymentRepository(ctx),
            new WalletRepository(ctx),
            new BookingRepository(ctx),
            payOs,
            new UnitOfWork(ctx),
            NullLogger<PaymentService>.Instance,
            new FakeRedisLockService(),
            new FakeNotificationService(),
            new DisputeRepository(ctx));
        return (service, ctx, payOs);
    }

    /// <summary>
    /// Seeds a booking with a PAID deposit payment so verified collection is
    /// non-zero, then opens escrow as the deposit flow would.
    /// </summary>
    private static async Task<(long CustomerId, long OwnerId, long BookingId)> SeedDepositPaidBookingAsync(
        AppDbContext ctx, decimal walletBalance, decimal deposit, decimal total)
    {
        var (customerId, ownerId, bookingId) =
            await SeedApprovedBookingWithWalletAsync(ctx, walletBalance, deposit);
        var booking = await ctx.Bookings.SingleAsync(b => b.Id == bookingId);
        booking.TotalAmount = total;
        booking.Status = "DepositPaid";
        booking.EscrowStatus = "Held";
        booking.EscrowAmount = deposit;
        booking.EscrowHeldAt = DateTime.UtcNow;
        ctx.Payments.Add(new Payment
        {
            BookingId = bookingId,
            PayerId = customerId,
            Type = "BookingDeposit",
            Amount = deposit,
            Gateway = "Wallet",
            Status = PaymentStatus.Paid,
            PaidAt = DateTime.UtcNow,
            IdempotencyKey = $"seed-deposit-{bookingId}",
        });
        await ctx.SaveChangesAsync();
        return (customerId, ownerId, bookingId);
    }

    [Fact]
    public async Task PayRemainingWithWallet_DeductsWalletAndFundsEscrow()
    {
        var (service, ctx, _) = CreateLinkService(Guid.NewGuid().ToString());
        var (customerId, _, bookingId) = await SeedDepositPaidBookingAsync(
            ctx, walletBalance: 1_000_000m, deposit: 400_000m, total: 800_000m);

        var result = await service.PayRemainingWithWalletAsync(bookingId, customerId);

        result.Amount.Should().Be(400_000m);
        ctx.Wallets.Single(w => w.UserId == customerId).Balance.Should().Be(600_000m);
        ctx.Wallets.Single(w => w.UserId == customerId).TotalSpent.Should().Be(400_000m);

        var booking = await ctx.Bookings.SingleAsync(b => b.Id == bookingId);
        booking.EscrowAmount.Should().Be(800_000m);
        booking.EscrowStatus.Should().Be("Held");

        var balancePayment = ctx.Payments.Single(p => p.Type == PaymentService.BookingBalanceType);
        balancePayment.Amount.Should().Be(400_000m);
        balancePayment.Gateway.Should().Be("Wallet");
        balancePayment.Status.Should().Be(PaymentStatus.Paid);
    }

    [Fact]
    public async Task PayRemainingWithWallet_Twice_DoesNotDoubleCharge()
    {
        var (service, ctx, _) = CreateLinkService(Guid.NewGuid().ToString());
        var (customerId, _, bookingId) = await SeedDepositPaidBookingAsync(
            ctx, walletBalance: 1_000_000m, deposit: 400_000m, total: 800_000m);

        await service.PayRemainingWithWalletAsync(bookingId, customerId);

        var act = async () => await service.PayRemainingWithWalletAsync(bookingId, customerId);
        (await act.Should().ThrowAsync<ValidationException>())
            .Which.Errors.Should().ContainSingle(e => e.Contains("thanh toán đủ"));

        ctx.Wallets.Single(w => w.UserId == customerId).Balance.Should().Be(600_000m);
        ctx.Bookings.Single(b => b.Id == bookingId).EscrowAmount.Should().Be(800_000m);
    }

    [Fact]
    public async Task PayRemainingWithWallet_WhenBalanceInsufficient_RejectsWithoutChanges()
    {
        var (service, ctx, _) = CreateLinkService(Guid.NewGuid().ToString());
        var (customerId, _, bookingId) = await SeedDepositPaidBookingAsync(
            ctx, walletBalance: 100_000m, deposit: 400_000m, total: 800_000m);

        var act = async () => await service.PayRemainingWithWalletAsync(bookingId, customerId);
        (await act.Should().ThrowAsync<ValidationException>())
            .Which.Errors.Should().ContainSingle(e => e.Contains("Số dư ví không đủ"));

        ctx.Wallets.Single(w => w.UserId == customerId).Balance.Should().Be(100_000m);
        ctx.Bookings.Single(b => b.Id == bookingId).EscrowAmount.Should().Be(400_000m);
        ctx.Payments.Should().ContainSingle(p => p.Type == "BookingDeposit");
    }

    [Fact]
    public async Task GetBookingPaymentSummary_ComputesVerifiedOutstanding()
    {
        var (service, ctx, _) = CreateLinkService(Guid.NewGuid().ToString());
        var (customerId, ownerId, bookingId) = await SeedDepositPaidBookingAsync(
            ctx, walletBalance: 0m, deposit: 400_000m, total: 800_000m);

        var customerView = await service.GetBookingPaymentSummaryAsync(bookingId, customerId);
        customerView.VerifiedCollected.Should().Be(400_000m);
        customerView.OutstandingAmount.Should().Be(400_000m);
        customerView.CanPayOutstanding.Should().BeTrue();

        var ownerView = await service.GetBookingPaymentSummaryAsync(bookingId, ownerId);
        ownerView.CanPayOutstanding.Should().BeFalse();
        ownerView.OutstandingAmount.Should().Be(400_000m);
    }

    [Fact]
    public async Task CreateRemainingPaymentLink_ChargesOnlyOutstandingAmount()
    {
        var (service, ctx, payOs) = CreateLinkService(Guid.NewGuid().ToString());
        var (customerId, _, bookingId) = await SeedDepositPaidBookingAsync(
            ctx, walletBalance: 0m, deposit: 400_000m, total: 800_000m);

        var result = await service.CreateRemainingPaymentLinkAsync(bookingId, customerId);

        result.CheckoutUrl.Should().Be("https://payos.test/checkout");
        payOs.CreatedLinks.Should().ContainSingle();
        payOs.CreatedLinks[0].Amount.Should().Be(400_000);

        var balancePayment = ctx.Payments.Single(p => p.Type == PaymentService.BookingBalanceType);
        balancePayment.Amount.Should().Be(400_000m);
        balancePayment.Status.Should().Be(PaymentStatus.Pending);
    }

    [Fact]
    public async Task CreateRemainingPaymentLink_WhenFullyPaid_Rejects()
    {
        var (service, ctx, _) = CreateLinkService(Guid.NewGuid().ToString());
        var (customerId, _, bookingId) = await SeedDepositPaidBookingAsync(
            ctx, walletBalance: 0m, deposit: 800_000m, total: 800_000m);

        var act = async () => await service.CreateRemainingPaymentLinkAsync(bookingId, customerId);
        (await act.Should().ThrowAsync<ValidationException>())
            .Which.Errors.Should().ContainSingle(e => e.Contains("thanh toán đủ"));
    }

    [Fact]
    public async Task RemainingWebhook_CreditsEscrowOnce()
    {
        var (service, ctx, _) = CreateLinkService(Guid.NewGuid().ToString());
        var (_, _, bookingId) = await SeedDepositPaidBookingAsync(
            ctx, walletBalance: 0m, deposit: 400_000m, total: 800_000m);
        ctx.Payments.Add(new Payment
        {
            BookingId = bookingId,
            PayerId = 701,
            Type = PaymentService.BookingBalanceType,
            Amount = 400_000m,
            Gateway = "PayOS",
            Status = PaymentStatus.Pending,
            OrderCode = 555_001,
            IdempotencyKey = "seed-balance",
        });
        await ctx.SaveChangesAsync();

        var data = new WebhookPaymentData(555_001, 400_000m, "bank-ref", "link");
        await service.HandlePaymentConfirmedAsync(data);
        await service.HandlePaymentConfirmedAsync(data);

        var booking = await ctx.Bookings.SingleAsync(b => b.Id == bookingId);
        booking.EscrowAmount.Should().Be(800_000m);

        var balancePayment = ctx.Payments.Single(p => p.Type == PaymentService.BookingBalanceType);
        balancePayment.Status.Should().Be(PaymentStatus.Paid);

        // PayOS money is parked in the wallet then moved into escrow, so the
        // customer's wallet must not keep the collected amount.
        ctx.Wallets.Single(w => w.UserId == 701).Balance.Should().Be(0m);
    }

    [Fact]
    public async Task RemainingWebhook_StaleLinkAfterPartialWalletPayment_IsRefunded()
    {
        var (service, ctx, _) = CreateLinkService(Guid.NewGuid().ToString());
        var (customerId, _, bookingId) = await SeedDepositPaidBookingAsync(
            ctx, walletBalance: 0m, deposit: 400_000m, total: 800_000m);

        // The customer already paid 200k of the remainder by wallet, closing part
        // of the gap. The old PayOS link still exists for the original 400k.
        ctx.Payments.Add(new Payment
        {
            BookingId = bookingId,
            PayerId = customerId,
            Type = PaymentService.BookingBalanceType,
            Amount = 200_000m,
            Gateway = "Wallet",
            Status = PaymentStatus.Paid,
            PaidAt = DateTime.UtcNow,
            IdempotencyKey = "seed-balance-wallet-partial",
        });
        var booking = await ctx.Bookings.SingleAsync(b => b.Id == bookingId);
        booking.EscrowAmount = 600_000m;
        ctx.Payments.Add(new Payment
        {
            BookingId = bookingId,
            PayerId = customerId,
            Type = PaymentService.BookingBalanceType,
            Amount = 400_000m,
            Gateway = "PayOS",
            Status = PaymentStatus.Pending,
            OrderCode = 555_003,
            IdempotencyKey = "seed-balance-stale",
        });
        await ctx.SaveChangesAsync();

        await service.HandlePaymentConfirmedAsync(
            new WebhookPaymentData(555_003, 400_000m, "bank-ref", "link"));

        // Only 200k was actually still owed, so the stale 400k receipt must not
        // inflate escrow: it is refunded to the customer's wallet instead.
        ctx.Bookings.Single(b => b.Id == bookingId).EscrowAmount.Should().Be(600_000m);
        var stale = ctx.Payments.Single(p => p.OrderCode == 555_003);
        stale.Status.Should().Be(PaymentStatus.Refunded);
        stale.RefundedAmount.Should().Be(400_000m);
        ctx.Wallets.Single(w => w.UserId == customerId).Balance.Should().Be(400_000m);
    }
}
