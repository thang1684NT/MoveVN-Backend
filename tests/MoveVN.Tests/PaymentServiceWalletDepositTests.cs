using FluentAssertions;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Diagnostics;
using Microsoft.Extensions.Logging.Abstractions;
using MoveVN.Application.Common.Exceptions;
using MoveVN.Application.Common.Interfaces;
using MoveVN.Application.Common.Models;
using MoveVN.Application.Interfaces;
using MoveVN.Application.Modules.Notifications.DTOs;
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

public partial class PaymentServiceWalletDepositTests
{
    private sealed class FakeRedisLockService : IRedisLockService
    {
        public bool Busy { get; set; }
        public int Released { get; private set; }

        public Task<RedisLock?> AcquireLockAsync(string lockKey, TimeSpan expiry, CancellationToken cancellationToken = default)
            => Task.FromResult<RedisLock?>(Busy ? null : new RedisLock(lockKey, "test", DateTime.UtcNow));

        public Task ReleaseLockAsync(RedisLock lockObj, CancellationToken cancellationToken = default)
        {
            Released++;
            return Task.CompletedTask;
        }
    }

    private sealed class FakeNotificationService : INotificationService
    {
        public List<CreateNotificationRequest> Created { get; } = [];
        public Task<PagedResult<NotificationResponse>> GetMineAsync(bool? unreadOnly, int page, int pageSize, CancellationToken cancellationToken = default, string? lang = null, string? category = null) => throw new NotImplementedException();
        public Task<NotificationUnreadCountResponse> GetUnreadCountAsync(CancellationToken cancellationToken = default) => throw new NotImplementedException();
        public Task<NotificationResponse> MarkAsReadAsync(long id, CancellationToken cancellationToken = default, string? lang = null) => Task.FromResult(new NotificationResponse { Id = id });
        public Task<MarkAllNotificationsReadResponse> MarkAllAsReadAsync(CancellationToken cancellationToken = default) => throw new NotImplementedException();
        public Task<NotificationResponse> CreateAsync(CreateNotificationRequest request, CancellationToken cancellationToken = default)
        {
            Created.Add(request);
            return Task.FromResult(new NotificationResponse { Id = 0, Title = request.Title });
        }
        public Task<BroadcastNotificationResponse> BroadcastAsync(BroadcastNotificationRequest request, CancellationToken cancellationToken = default) => throw new NotImplementedException();
    }

    private sealed class FakePayOsService : IPayOsService
    {
        public List<long> CancelledOrderCodes { get; } = [];
        public Task<PaymentLinkResult> CreatePaymentLinkAsync(CreatePaymentLinkInput input) => throw new NotImplementedException();
        public Task<PaymentLinkInfo> GetPaymentLinkInfoAsync(long orderCode) => throw new NotImplementedException();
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

    private static AppDbContext CreateContext(string dbName)
    {
        var options = new DbContextOptionsBuilder<AppDbContext>()
            .UseInMemoryDatabase(dbName)
            .ConfigureWarnings(w => w.Ignore(InMemoryEventId.TransactionIgnoredWarning))
            .Options;
        return new AppDbContext(options);
    }

    private static (PaymentService Service, AppDbContext Ctx, FakeNotificationService Notifications, FakePayOsService PayOs) CreateService(string dbName)
    {
        var ctx = CreateContext(dbName);
        var notifications = new FakeNotificationService();
        var payOs = new FakePayOsService();
        var service = new PaymentService(
            new PaymentRepository(ctx),
            new WalletRepository(ctx),
            new BookingRepository(ctx),
            payOs,
            new UnitOfWork(ctx),
            NullLogger<PaymentService>.Instance,
            new FakeRedisLockService(),
            notifications,
            new DisputeRepository(ctx));
        return (service, ctx, notifications, payOs);
    }

    private static async Task<(long CustomerId, long OwnerId, long BookingId)> SeedApprovedBookingWithWalletAsync(
        AppDbContext ctx, decimal balance, decimal deposit, DateTime? startDate = null)
    {
        ctx.Users.AddRange(
            new User { Id = 701, Status = "Active", Email = "cust@test.com", FullName = "Wallet Customer" },
            new User { Id = 702, Status = "Active", Email = "own@test.com", FullName = "Wallet Owner" });
        await ctx.SaveChangesAsync();

        await BookingPostgresFixture.SeedApprovedVehicleAsync(ctx, 9001, 702);
        await ctx.Wallets.AddAsync(new Wallet { UserId = 701, Balance = balance });
        await ctx.SaveChangesAsync();

        var start = startDate ?? DateTime.UtcNow.AddDays(3);
        var booking = new Booking
        {
            BookingCode = "BK-WALLET-001",
            CustomerId = 701,
            OwnerId = 702,
            VehicleId = 9001,
            StartDate = start,
            EndDate = start.AddDays(3),
            TotalDays = 3,
            DepositAmount = deposit,
            TotalAmount = deposit * 2,
            EscrowAmount = 0,
            EscrowStatus = "None",
            Status = "Approved",
            PlatformFee = 0,
            CreatedAt = start.AddDays(-5),
            UpdatedAt = start.AddDays(-5),
        };
        ctx.Bookings.Add(booking);
        await ctx.SaveChangesAsync();
        return (701, 702, booking.Id);
    }

    [Fact]
    public async Task PayDepositWithWallet_DeductsWalletAndAdvancesBooking()
    {
        const string db = "wallet-dep-ok";
        var (service, ctx, notifications, _) = CreateService(db);
        var (customerId, ownerId, bookingId) = await SeedApprovedBookingWithWalletAsync(ctx, 1_000_000m, 500_000m);

        var result = await service.PayDepositWithWalletAsync(bookingId, customerId);

        result.Status.Should().Be("DepositPaid");
        result.Amount.Should().Be(500_000m);

        var wallet = ctx.Wallets.Single(w => w.UserId == customerId);
        wallet.Balance.Should().Be(500_000m);
        wallet.TotalSpent.Should().Be(500_000m);

        var payment = ctx.Payments.Single();
        payment.Type.Should().Be("BookingDeposit");
        payment.Gateway.Should().Be("Wallet");
        payment.Status.Should().Be(PaymentStatus.Paid);
        payment.Amount.Should().Be(500_000m);
        payment.IdempotencyKey.Should().Be($"wallet_deposit_{bookingId}");

        var tx = ctx.WalletTransactions.Single();
        tx.Type.Should().Be(WalletTransactionType.BookingPayment);
        tx.Amount.Should().Be(-500_000m);

        var booking = ctx.Bookings.Single(b => b.Id == bookingId);
        booking.Status.Should().Be("DepositPaid");
        booking.EscrowAmount.Should().Be(500_000m);
        booking.EscrowStatus.Should().Be("Held");
        booking.EscrowHeldAt.Should().NotBeNull();

        ctx.BookingStatusHistory.Should().Contain(h => h.BookingId == bookingId && h.FromStatus == "Approved" && h.ToStatus == "DepositPaid");
        notifications.Created.Should().Contain(n => n.UserId == ownerId && n.Title.Contains("đã thanh toán cọc"));
        notifications.Created.Should().Contain(n => n.UserId == customerId && n.Title.Contains("Thanh toán cọc thành công"));
    }

    [Fact]
    public async Task PayDepositWithWallet_WhenInsufficientBalance_RejectsWithoutChanges()
    {
        const string db = "wallet-dep-insufficient";
        var (service, ctx, _, _) = CreateService(db);
        var (customerId, _, bookingId) = await SeedApprovedBookingWithWalletAsync(ctx, 100_000m, 500_000m);

        var act = async () => await service.PayDepositWithWalletAsync(bookingId, customerId);

        (await act.Should().ThrowAsync<ValidationException>()).Which.Errors.Should().ContainSingle(e => e.Contains("Số dư ví không đủ"));

        ctx.Wallets.Single().Balance.Should().Be(100_000m);
        ctx.Payments.Should().BeEmpty();
        ctx.WalletTransactions.Should().BeEmpty();
        ctx.Bookings.Single().Status.Should().Be("Approved");
    }

    [Fact]
    public async Task PayDepositWithWallet_WhenBookingNotApproved_Rejects()
    {
        const string db = "wallet-dep-not-approved";
        var (service, ctx, _, _) = CreateService(db);
        var (customerId, _, bookingId) = await SeedApprovedBookingWithWalletAsync(ctx, 1_000_000m, 500_000m);
        var booking = ctx.Bookings.Single();
        booking.Status = "DepositPaid";
        booking.EscrowStatus = "Held";
        booking.EscrowAmount = 500_000m;
        await ctx.SaveChangesAsync();

        var act = async () => await service.PayDepositWithWalletAsync(bookingId, customerId);

        (await act.Should().ThrowAsync<ValidationException>()).Which.Errors.Should().ContainSingle(e => e.Contains("chờ thanh toán cọc"));
        ctx.Wallets.Single().Balance.Should().Be(1_000_000m);
        ctx.Payments.Should().BeEmpty();
    }

    [Fact]
    public async Task PayDepositWithWallet_WhenStartDatePassed_Rejects()
    {
        const string db = "wallet-dep-too-late";
        var (service, ctx, _, _) = CreateService(db);
        var (customerId, _, bookingId) = await SeedApprovedBookingWithWalletAsync(ctx, 1_000_000m, 500_000m, startDate: DateTime.UtcNow.AddMinutes(-5));

        var act = async () => await service.PayDepositWithWalletAsync(bookingId, customerId);

        (await act.Should().ThrowAsync<ValidationException>()).Which.Errors.Should().ContainSingle(e => e.Contains("Đã đến giờ nhận xe"));
        ctx.Bookings.Single().Status.Should().Be("Approved");
        ctx.Wallets.Single().Balance.Should().Be(1_000_000m);
        ctx.WalletTransactions.Should().BeEmpty();
    }

    [Fact]
    public async Task PayDepositWithWallet_WhenLockBusy_Rejects()
    {
        const string db = "wallet-dep-busy";
        var ctx = CreateContext(db);
        var (_, _, bookingId) = await SeedApprovedBookingWithWalletAsync(ctx, 1_000_000m, 500_000m);
        var notifications = new FakeNotificationService();
        var payOs = new FakePayOsService();
        var service = new PaymentService(
            new PaymentRepository(ctx),
            new WalletRepository(ctx),
            new BookingRepository(ctx),
            payOs,
            new UnitOfWork(ctx),
            NullLogger<PaymentService>.Instance,
            new FakeRedisLockService { Busy = true },
            notifications,
            new DisputeRepository(ctx));

        var act = async () => await service.PayDepositWithWalletAsync(bookingId, 701);

        (await act.Should().ThrowAsync<ValidationException>()).Which.Errors.Should().ContainSingle(e => e.Contains("đang được xử lý"));
        ctx.Wallets.Single().Balance.Should().Be(1_000_000m);
    }

    [Fact]
    public async Task PayDepositWithWallet_WhenPendingPayOsLinkExists_CancelsIt()
    {
        const string db = "wallet-dep-cancel-pending";
        var (service, ctx, _, payOs) = CreateService(db);
        var (customerId, _, bookingId) = await SeedApprovedBookingWithWalletAsync(ctx, 1_000_000m, 500_000m);
        ctx.Payments.Add(new Payment
        {
            BookingId = bookingId,
            PayerId = customerId,
            Type = "BookingDeposit",
            Amount = 500_000m,
            Gateway = "PayOS",
            Status = PaymentStatus.Pending,
            OrderCode = 9876543210,
            IdempotencyKey = Guid.NewGuid().ToString()
        });
        await ctx.SaveChangesAsync();

        var result = await service.PayDepositWithWalletAsync(bookingId, customerId);

        result.Status.Should().Be("DepositPaid");
        var pending = ctx.Payments.Single(p => p.OrderCode == 9876543210);
        pending.Status.Should().Be(PaymentStatus.Cancelled);
        payOs.CancelledOrderCodes.Should().Contain(9876543210);
    }

    [Fact]
    public async Task PayDepositWithWallet_CancelsOverlappingBookings()
    {
        const string db = "wallet-dep-overlap";
        var (service, ctx, notifications, _) = CreateService(db);
        var (customerId, _, bookingId) = await SeedApprovedBookingWithWalletAsync(ctx, 1_000_000m, 500_000m);

        var start = ctx.Bookings.Single().StartDate;
        var overlap = new Booking
        {
            BookingCode = "BK-WALLET-002",
            CustomerId = 703,
            OwnerId = 702,
            VehicleId = 9001,
            StartDate = start.AddDays(1),
            EndDate = start.AddDays(2),
            TotalDays = 1,
            DepositAmount = 100_000m,
            Status = "Approved",
            CreatedAt = DateTime.UtcNow,
            UpdatedAt = DateTime.UtcNow,
        };
        ctx.Bookings.Add(overlap);
        await ctx.SaveChangesAsync();
        var overlapId = overlap.Id;

        await service.PayDepositWithWalletAsync(bookingId, customerId);

        var cancelled = ctx.Bookings.Single(b => b.Id == overlapId);
        cancelled.Status.Should().Be("Cancelled");
        cancelled.CancelReason.Should().Be("Xe đã có khách khác thanh toán cọc thành công.");
        ctx.BookingStatusHistory.Should().Contain(h => h.BookingId == overlapId && h.ToStatus == "Cancelled" && h.Note.Contains("trùng lịch"));
        notifications.Created.Should().Contain(n => n.UserId == 703 && n.Title.Contains("trùng lịch"));
    }

    [Fact]
    public async Task ExtensionWebhook_AllocatesOnceAndClearsDeadline()
    {
        var (service, ctx, _, _) = CreateService(Guid.NewGuid().ToString());
        var (_, _, bookingId) = await SeedApprovedBookingWithWalletAsync(ctx, 50_000m, 300_000m);
        var booking = await ctx.Bookings.SingleAsync();
        booking.Status = "InProgress";
        booking.EscrowStatus = "Held";
        booking.EscrowAmount = 200_000m;
        booking.PaymentDueAt = DateTime.UtcNow.AddHours(1);
        ctx.Payments.Add(new Payment { BookingId = bookingId, PayerId = 701, Type = "BookingDepositTopUp",
            Amount = 100_000m, OrderCode = 123, Status = "Pending", ContractVersion = "1.1" });
        await ctx.SaveChangesAsync();
        var data = new WebhookPaymentData(123, 100_000, "bank-ref", "link");
        await service.HandlePaymentConfirmedAsync(data);
        await service.HandlePaymentConfirmedAsync(data);
        Assert.Equal(300_000m, booking.EscrowAmount);
        Assert.Null(booking.PaymentDueAt);
        Assert.Equal(50_000m, ctx.Wallets.Single().Balance);
        Assert.Equal("Paid", ctx.Payments.Single().Status);
        Assert.Equal(2, ctx.WalletTransactions.Count());
    }

    [Theory]
    [InlineData("Pending")]
    [InlineData("Cancelled")]
    [InlineData("Expired")]
    [InlineData("Failed")]
    public async Task LateDeposit_IsReturnedToWalletOnceAndNeverCountedAsHeldDeposit(string paymentStatus)
    {
        var (service, ctx, _, _) = CreateService(Guid.NewGuid().ToString());
        var (_, _, bookingId) = await SeedApprovedBookingWithWalletAsync(ctx, 0m, 200_000m);
        var booking = await ctx.Bookings.SingleAsync();
        booking.Status = "DepositPaid";
        booking.EscrowStatus = "Held";
        booking.EscrowAmount = 200_000m;
        ctx.Payments.Add(new Payment { BookingId = bookingId, PayerId = 701, Type = "BookingDeposit",
            Amount = 200_000m, OrderCode = 456, Status = paymentStatus });
        await ctx.SaveChangesAsync();
        var data = new WebhookPaymentData(456, 200_000, "bank-ref", "link");
        await service.HandlePaymentConfirmedAsync(data);
        await service.HandlePaymentConfirmedAsync(data);
        Assert.Equal(200_000m, booking.EscrowAmount);
        Assert.Equal(200_000m, ctx.Wallets.Single().Balance);
        Assert.Equal("Refunded", ctx.Payments.Single().Status);
        Assert.Equal(200_000m, ctx.Payments.Single().RefundedAmount);
        Assert.Single(ctx.WalletTransactions);
    }

    [Fact]
    public async Task MismatchedDeposit_CreditsActualReceiptWithoutFundingBooking()
    {
        var (service, ctx, _, _) = CreateService(Guid.NewGuid().ToString());
        var (_, _, bookingId) = await SeedApprovedBookingWithWalletAsync(ctx, 0m, 200_000m);
        ctx.Payments.Add(new Payment { BookingId = bookingId, PayerId = 701, Type = "BookingDeposit",
            Amount = 200_000m, OrderCode = 789, Status = "Pending" });
        await ctx.SaveChangesAsync();
        await service.HandlePaymentConfirmedAsync(new WebhookPaymentData(789, 190_000, "ref", "link"));
        Assert.Equal(190_000m, ctx.Wallets.Single().Balance);
        Assert.Equal(0m, ctx.Bookings.Single().EscrowAmount);
        Assert.Equal("Approved", ctx.Bookings.Single().Status);
        Assert.Equal("Refunded", ctx.Payments.Single().Status);
    }

}
