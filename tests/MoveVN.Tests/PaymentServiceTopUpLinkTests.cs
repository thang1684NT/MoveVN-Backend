using FluentAssertions;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Logging.Abstractions;
using MoveVN.Application.Interfaces;
using MoveVN.Application.Modules.Payments.Services;
using MoveVN.Domain.Entities;
using MoveVN.Domain.Enums;
using MoveVN.Infrastructure.Persistence;
using MoveVN.Infrastructure.Persistence.Repositories;
using MoveVN.Infrastructure.Persistence.Repositories.Bookings;
using MoveVN.Infrastructure.Persistence.Repositories.Disputes;
using Xunit;

namespace MoveVN.Tests;

// Regression: khi link cọc bổ sung (gia hạn) cũ đã chết trên PayOS, tái dùng
// orderCode cũ bị PayOS từ chối và khách kẹt không thanh toán được. Service
// phải hủy link cũ + sinh orderCode mới; nếu link cũ vừa PAID thì đối soát
// luôn, không mở link mới.
public partial class PaymentServiceWalletDepositTests
{
    private sealed class TopUpPayOsService : IPayOsService
    {
        public string LinkStatus { get; set; } = "PENDING";
        public int AmountPaid { get; set; }
        public bool FailStatusLookup { get; set; }
        public List<CreatePaymentLinkInput> CreatedLinks { get; } = [];
        public List<long> CancelledOrderCodes { get; } = [];

        public Task<PaymentLinkResult> CreatePaymentLinkAsync(CreatePaymentLinkInput input)
        {
            CreatedLinks.Add(input);
            return Task.FromResult(new PaymentLinkResult
            {
                CheckoutUrl = "https://payos.test/checkout",
                QrCode = "qr-data",
                PaymentLinkId = "plink-topup",
                OrderCode = input.OrderCode,
                Bin = "970418",
                AccountNumber = "0123456789",
                AccountName = "NGUYEN VAN LINH",
                ExpiredAt = 1_800_000_000,
            });
        }

        public Task<PaymentLinkInfo> GetPaymentLinkInfoAsync(long orderCode)
        {
            if (FailStatusLookup)
                throw new InvalidOperationException("PayOS unavailable");
            return Task.FromResult(new PaymentLinkInfo
            {
                OrderCode = orderCode,
                AmountPaid = AmountPaid,
                Status = LinkStatus,
            });
        }

        public Task CancelPaymentLinkAsync(long orderCode, string reason)
        {
            CancelledOrderCodes.Add(orderCode);
            return Task.CompletedTask;
        }

        public Task<PayoutResult> CreatePayoutAsync(CreatePayoutInput input) => throw new NotImplementedException();
        public Task<PayoutInfo> GetPayoutInfoAsync(string payoutId) => throw new NotImplementedException();
        public Task<decimal> GetPayoutBalanceAsync() => throw new NotImplementedException();
        public Task<bool> VerifyWebhookSignatureAsync(string rawBody) => throw new NotImplementedException();
    }

    private static (PaymentService Service, AppDbContext Ctx, TopUpPayOsService PayOs) CreateTopUpService(string dbName)
    {
        var ctx = CreateContext(dbName);
        var payOs = new TopUpPayOsService();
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
    /// Booking giữ escrow (đã cọc base) + khoản cọc bổ sung gia hạn đang chờ
    /// thanh toán với link PayOS cũ orderCode đã biết.
    /// </summary>
    private static async Task<(long CustomerId, long OwnerId, long BookingId)> SeedTopUpDueBookingAsync(
        AppDbContext ctx, decimal escrow, decimal topUp, long oldOrderCode)
    {
        ctx.Users.AddRange(
            new User { Id = 801, Status = "Active", Email = "topup-cust@test.com", FullName = "TopUp Customer" },
            new User { Id = 802, Status = "Active", Email = "topup-own@test.com", FullName = "TopUp Owner" });
        await ctx.SaveChangesAsync();

        await BookingPostgresFixture.SeedApprovedVehicleAsync(ctx, 9201, 802);
        var start = DateTime.UtcNow.AddDays(5);
        var booking = new Booking
        {
            BookingCode = "BK-TOPUP-001",
            CustomerId = 801,
            OwnerId = 802,
            VehicleId = 9201,
            StartDate = start,
            EndDate = start.AddDays(3),
            TotalDays = 3,
            DepositAmount = escrow + topUp,
            TotalAmount = (escrow + topUp) * 2,
            EscrowAmount = escrow,
            EscrowStatus = "Held",
            EscrowHeldAt = DateTime.UtcNow.AddDays(-1),
            Status = "DepositPaid",
            PaymentDueAt = DateTime.UtcNow.AddHours(1),
            PlatformFee = 0,
            CreatedAt = DateTime.UtcNow.AddDays(-2),
            UpdatedAt = DateTime.UtcNow.AddDays(-2),
        };
        ctx.Bookings.Add(booking);
        await ctx.SaveChangesAsync();

        ctx.Payments.Add(new Payment
        {
            BookingId = booking.Id,
            PayerId = 801,
            Type = PaymentService.BookingDepositTopUpType,
            ContractVersion = "2",
            Amount = topUp,
            Gateway = "PayOS",
            Status = PaymentStatus.Pending,
            OrderCode = oldOrderCode,
            GatewayTransactionId = "plink-old",
            IdempotencyKey = $"seed-topup-{booking.Id}",
        });
        await ctx.SaveChangesAsync();
        return (801, 802, booking.Id);
    }

    [Theory]
    [InlineData("PENDING")]
    [InlineData("CANCELLED")]
    [InlineData("EXPIRED")]
    public async Task CreateBookingTopUpLink_WhenOldLinkDead_CancelsOldAndIssuesNewOrderCode(string payOsStatus)
    {
        const long oldCode = 777_001;
        var (service, ctx, payOs) = CreateTopUpService(Guid.NewGuid().ToString());
        var (customerId, _, bookingId) = await SeedTopUpDueBookingAsync(
            ctx, escrow: 500_000m, topUp: 200_000m, oldOrderCode: oldCode);
        payOs.LinkStatus = payOsStatus;

        var result = await service.CreateBookingTopUpLinkAsync(bookingId, customerId);

        result.CheckoutUrl.Should().Be("https://payos.test/checkout");
        result.OrderCode.Should().NotBe(oldCode);
        result.Amount.Should().Be(200_000m);
        result.Bin.Should().Be("970418");
        result.AccountNumber.Should().Be("0123456789");
        result.AccountName.Should().Be("NGUYEN VAN LINH");
        result.ExpiredAt.Should().Be(1_800_000_000);
        payOs.CancelledOrderCodes.Should().Contain(oldCode);
        payOs.CreatedLinks.Should().ContainSingle();
        payOs.CreatedLinks[0].OrderCode.Should().Be(result.OrderCode);
        payOs.CreatedLinks[0].Amount.Should().Be(200_000);

        var payments = ctx.Payments.Where(p => p.Type == PaymentService.BookingDepositTopUpType).ToList();
        payments.Should().HaveCount(2);
        payments.Single(p => p.OrderCode == oldCode).Status.Should().Be(PaymentStatus.Cancelled);
        payments.Single(p => p.OrderCode == result.OrderCode).Status.Should().Be(PaymentStatus.Pending);
    }

    [Fact]
    public async Task CreateBookingTopUpLink_WhenOldLinkStatusUnreadable_StillIssuesNewLink()
    {
        const long oldCode = 777_002;
        var (service, ctx, payOs) = CreateTopUpService(Guid.NewGuid().ToString());
        var (customerId, _, bookingId) = await SeedTopUpDueBookingAsync(
            ctx, escrow: 500_000m, topUp: 200_000m, oldOrderCode: oldCode);
        payOs.FailStatusLookup = true;

        var result = await service.CreateBookingTopUpLinkAsync(bookingId, customerId);

        result.CheckoutUrl.Should().Be("https://payos.test/checkout");
        result.OrderCode.Should().NotBe(oldCode);
        payOs.CreatedLinks.Should().ContainSingle();

        var payments = ctx.Payments.Where(p => p.Type == PaymentService.BookingDepositTopUpType).ToList();
        payments.Should().HaveCount(2);
        payments.Single(p => p.OrderCode == oldCode).Status.Should().Be(PaymentStatus.Cancelled);
    }

    [Fact]
    public async Task CreateBookingTopUpLink_WhenOldLinkAlreadyPaid_ConfirmsWithoutNewLink()
    {
        const long oldCode = 777_003;
        var (service, ctx, payOs) = CreateTopUpService(Guid.NewGuid().ToString());
        var (customerId, _, bookingId) = await SeedTopUpDueBookingAsync(
            ctx, escrow: 500_000m, topUp: 200_000m, oldOrderCode: oldCode);
        payOs.LinkStatus = "PAID";
        payOs.AmountPaid = 200_000;

        var result = await service.CreateBookingTopUpLinkAsync(bookingId, customerId);

        result.CheckoutUrl.Should().BeEmpty();
        result.OrderCode.Should().Be(oldCode);
        payOs.CreatedLinks.Should().BeEmpty();
        payOs.CancelledOrderCodes.Should().BeEmpty();

        ctx.Payments.Single(p => p.OrderCode == oldCode).Status.Should().Be(PaymentStatus.Paid);
        var booking = ctx.Bookings.Single(b => b.Id == bookingId);
        booking.EscrowAmount.Should().Be(700_000m);
        booking.PaymentDueAt.Should().BeNull();
        ctx.Wallets.Single(w => w.UserId == customerId).Balance.Should().Be(0m);
    }
}
