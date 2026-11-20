using FluentAssertions;
using MoveVN.Application.Modules.Payments.Services;
using MoveVN.Domain.Entities;
using MoveVN.Domain.Enums;
using MoveVN.Infrastructure.Persistence;
using MoveVN.Infrastructure.Persistence.Repositories;
using MoveVN.Infrastructure.Persistence.Repositories.Bookings;
using MoveVN.Infrastructure.Persistence.Repositories.Disputes;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Logging.Abstractions;
using Xunit;

namespace MoveVN.Tests;

// Hủy link PayOS đang chờ: chỉ chủ giao dịch/Staff/Admin, chỉ khi còn Pending,
// PayOS lỗi vẫn đánh Cancelled cục bộ để khách không kẹt Pending.
public partial class PaymentServiceWalletDepositTests
{
    private static (PaymentService Service, AppDbContext Ctx, FakePayOsService PayOs) CreateCancelService(string dbName)
    {
        var ctx = CreateContext(dbName);
        var payOs = new FakePayOsService();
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

    private static async Task<Payment> SeedPendingPaymentAsync(AppDbContext ctx, long payerId, long orderCode, string status = PaymentStatus.Pending)
    {
        ctx.Users.Add(new User { Id = payerId, Email = $"payer-{payerId}@test.com", FullName = $"Payer {payerId}" });
        await ctx.SaveChangesAsync();

        var payment = new Payment
        {
            BookingId = 0,
            PayerId = payerId,
            Type = "BookingDeposit",
            ContractVersion = "2",
            Amount = 150_000m,
            Gateway = "PayOS",
            Status = status,
            OrderCode = orderCode,
            GatewayTransactionId = "plink-cancel-test",
            IdempotencyKey = $"seed-cancel-{orderCode}",
        };
        ctx.Payments.Add(payment);
        await ctx.SaveChangesAsync();
        return payment;
    }

    [Fact]
    public async Task CancelPendingPaymentLink_MarksCancelledAndCallsPayOs()
    {
        const long orderCode = 888_001;
        var (service, ctx, payOs) = CreateCancelService(Guid.NewGuid().ToString());
        await SeedPendingPaymentAsync(ctx, payerId: 901, orderCode);

        var result = await service.CancelPendingPaymentLinkAsync(orderCode, requesterUserId: 901, isStaffOrAdmin: false);

        result.Status.Should().Be(PaymentStatus.Cancelled);
        result.IsConfirmed.Should().BeFalse();
        payOs.CancelledOrderCodes.Should().ContainSingle().Which.Should().Be(orderCode);

        var stored = await ctx.Payments.SingleAsync(p => p.OrderCode == orderCode);
        stored.Status.Should().Be(PaymentStatus.Cancelled);
    }

    [Fact]
    public async Task CancelPendingPaymentLink_ByNonOwner_ReturnsNotFoundAndKeepsPending()
    {
        const long orderCode = 888_002;
        var (service, ctx, payOs) = CreateCancelService(Guid.NewGuid().ToString());
        await SeedPendingPaymentAsync(ctx, payerId: 901, orderCode);

        var result = await service.CancelPendingPaymentLinkAsync(orderCode, requesterUserId: 902, isStaffOrAdmin: false);

        result.Status.Should().Be("NotFound");
        payOs.CancelledOrderCodes.Should().BeEmpty();

        var stored = await ctx.Payments.SingleAsync(p => p.OrderCode == orderCode);
        stored.Status.Should().Be(PaymentStatus.Pending);
    }

    [Fact]
    public async Task CancelPendingPaymentLink_ByStaff_Allowed()
    {
        const long orderCode = 888_003;
        var (service, ctx, payOs) = CreateCancelService(Guid.NewGuid().ToString());
        await SeedPendingPaymentAsync(ctx, payerId: 901, orderCode);

        var result = await service.CancelPendingPaymentLinkAsync(orderCode, requesterUserId: 999, isStaffOrAdmin: true);

        result.Status.Should().Be(PaymentStatus.Cancelled);
        payOs.CancelledOrderCodes.Should().ContainSingle().Which.Should().Be(orderCode);
    }

    [Fact]
    public async Task CancelPendingPaymentLink_AlreadyPaid_DoesNotCancel()
    {
        const long orderCode = 888_004;
        var (service, ctx, payOs) = CreateCancelService(Guid.NewGuid().ToString());
        await SeedPendingPaymentAsync(ctx, payerId: 901, orderCode, status: PaymentStatus.Paid);

        var result = await service.CancelPendingPaymentLinkAsync(orderCode, requesterUserId: 901, isStaffOrAdmin: false);

        result.Status.Should().Be(PaymentStatus.Paid);
        result.IsConfirmed.Should().BeTrue();
        payOs.CancelledOrderCodes.Should().BeEmpty();

        var stored = await ctx.Payments.SingleAsync(p => p.OrderCode == orderCode);
        stored.Status.Should().Be(PaymentStatus.Paid);
    }

    [Fact]
    public async Task CancelPendingPaymentLink_PayOsFails_StillCancelsLocally()
    {
        const long orderCode = 888_005;
        var (service, ctx, _) = CreateCancelService(Guid.NewGuid().ToString());
        await SeedPendingPaymentAsync(ctx, payerId: 901, orderCode);
        var failingPayOs = new ThrowingCancelPayOsService();
        var failingService = new PaymentService(
            new PaymentRepository(ctx),
            new WalletRepository(ctx),
            new BookingRepository(ctx),
            failingPayOs,
            new UnitOfWork(ctx),
            NullLogger<PaymentService>.Instance,
            new FakeRedisLockService(),
            new FakeNotificationService(),
            new DisputeRepository(ctx));

        var result = await failingService.CancelPendingPaymentLinkAsync(orderCode, requesterUserId: 901, isStaffOrAdmin: false);

        result.Status.Should().Be(PaymentStatus.Cancelled);
        var stored = await ctx.Payments.SingleAsync(p => p.OrderCode == orderCode);
        stored.Status.Should().Be(PaymentStatus.Cancelled);
    }

    private sealed class ThrowingCancelPayOsService : MoveVN.Application.Interfaces.IPayOsService
    {
        public Task<MoveVN.Application.Interfaces.PaymentLinkResult> CreatePaymentLinkAsync(MoveVN.Application.Interfaces.CreatePaymentLinkInput input) => throw new NotImplementedException();
        public Task<MoveVN.Application.Interfaces.PaymentLinkInfo> GetPaymentLinkInfoAsync(long orderCode) => throw new NotImplementedException();
        public Task CancelPaymentLinkAsync(long orderCode, string reason) => throw new InvalidOperationException("PayOS gateway down");
        public Task<MoveVN.Application.Interfaces.PayoutResult> CreatePayoutAsync(MoveVN.Application.Interfaces.CreatePayoutInput input) => throw new NotImplementedException();
        public Task<MoveVN.Application.Interfaces.PayoutInfo> GetPayoutInfoAsync(string payoutId) => throw new NotImplementedException();
        public Task<decimal> GetPayoutBalanceAsync() => throw new NotImplementedException();
        public Task<bool> VerifyWebhookSignatureAsync(string rawBody) => throw new NotImplementedException();
    }
}
