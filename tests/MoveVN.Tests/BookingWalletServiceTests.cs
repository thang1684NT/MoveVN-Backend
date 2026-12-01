using FluentAssertions;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Diagnostics;
using Microsoft.Extensions.Logging.Abstractions;
using MoveVN.Application.Interfaces;
using MoveVN.Application.Modules.Admin.DTOs;
using MoveVN.Application.Modules.Owner.DTOs;
using MoveVN.Application.Modules.Bookings.DTOs;
using MoveVN.Application.Modules.Bookings.Interfaces;
using MoveVN.Application.Modules.Bookings.Services;
using MoveVN.Application.Modules.Disputes.Interfaces;
using MoveVN.Application.Modules.Payments.Interfaces;
using MoveVN.Domain.Entities;
using MoveVN.Domain.Enums;
using MoveVN.Infrastructure.Persistence;
using MoveVN.Infrastructure.Persistence.Repositories;
using MoveVN.Infrastructure.Persistence.Repositories.Bookings;
using MoveVN.Infrastructure.Persistence.Repositories.Disputes;
using Xunit;

namespace MoveVN.Tests;

public partial class BookingWalletServiceTests
{
    private const long CustomerId = 601;
    private const long OwnerId = 602;

    [Fact]
    public async Task CheckoutSurcharge_OnlyAcceptedFeesAreCollected_AndStatusSurvivesReload()
    {
        var (service, db) = CreateService(Guid.NewGuid().ToString());
        var booking = await SeedDepositPaidBookingAsync(db, DateTime.UtcNow.AddDays(5));
        booking.Status = "Returned";
        db.Wallets.Add(new Wallet { UserId = OwnerId });
        db.BookingSurcharges.AddRange(
            new BookingSurcharge { BookingId = booking.Id, FeeType = "LateReturn", Status = "PendingConfirmation", Amount = 20_000m },
            new BookingSurcharge { BookingId = booking.Id, FeeType = "LateReturn", Status = "Unpaid", Amount = 30_000m });
        await db.SaveChangesAsync();
        (await service.TryCollectUnpaidSurchargesAsync(booking, DateTime.UtcNow)).Should().Be(30_000m);
        db.ChangeTracker.Clear();
        (await db.BookingSurcharges.SingleAsync(s => s.Amount == 30_000m)).Status.Should().Be("Charged");
        (await db.BookingSurcharges.SingleAsync(s => s.Amount == 20_000m)).Status.Should().Be("PendingConfirmation");
        booking = await db.Bookings.SingleAsync();
        (await service.TryCollectUnpaidSurchargesAsync(booking, DateTime.UtcNow)).Should().Be(0m);
        (await db.Wallets.SingleAsync(w => w.UserId == CustomerId)).Balance.Should().Be(70_000m);
        (await db.Wallets.SingleAsync(w => w.UserId == OwnerId)).Balance.Should().Be(30_000m);
        (await db.WalletTransactions.CountAsync()).Should().Be(2);
    }

    private sealed class ThrowingUserRepository : IUserRepository
    {
        public OwnerProfile? BankProfile { get; set; }
        public Task<User?> GetByIdAsync(long id, CancellationToken cancellationToken = default) =>
            Task.FromResult<User?>(new User { Id = id, FullName = $"Người dùng {id}" });
        public Task<OwnerProfile?> GetOwnerProfileByUserIdAsync(long userId, CancellationToken cancellationToken = default) => Task.FromResult(BankProfile);
        public Task<User?> GetByIdTrackedAsync(long id, CancellationToken cancellationToken = default) => throw new NotImplementedException();
        public Task<User?> GetByEmailAsync(string email, CancellationToken cancellationToken = default) => throw new NotImplementedException();
        public Task<bool> ExistsByEmailAsync(string email, CancellationToken cancellationToken = default) => throw new NotImplementedException();
        public Task<bool> ExistsByPhoneAsync(string phone, CancellationToken cancellationToken = default) => throw new NotImplementedException();
        public Task AddAsync(User user, CancellationToken cancellationToken = default) => throw new NotImplementedException();
        public Task AddCustomerProfileAsync(CustomerProfile profile, CancellationToken cancellationToken = default) => throw new NotImplementedException();
        public Task AddOwnerProfileAsync(OwnerProfile profile, CancellationToken cancellationToken = default) => throw new NotImplementedException();
        public Task AddStaffProfileAsync(StaffProfile profile, CancellationToken cancellationToken = default) => throw new NotImplementedException();
        public Task<StaffProfile?> GetStaffProfileByUserIdAsync(long userId, CancellationToken cancellationToken = default) => throw new NotImplementedException();
        public void Update(User user) => throw new NotImplementedException();
        public Task<CustomerProfile?> GetCustomerProfileByUserIdAsync(long userId, CancellationToken cancellationToken = default) => throw new NotImplementedException();
        public Task<CustomerProfile?> GetByNationalIdHashAsync(string hash, CancellationToken cancellationToken = default) => throw new NotImplementedException();
        public void UpdateCustomerProfile(CustomerProfile profile) => throw new NotImplementedException();
        public void UpdateOwnerProfile(OwnerProfile profile) => throw new NotImplementedException();
        public Task AddOwnerApplicationAsync(OwnerApplication application, CancellationToken cancellationToken = default) => throw new NotImplementedException();
        public Task<OwnerApplication?> GetLatestOwnerApplicationByUserIdAsync(long userId, CancellationToken cancellationToken = default) => throw new NotImplementedException();
        public Task<bool> HasActiveOwnerApplicationAsync(long userId, CancellationToken cancellationToken = default) => throw new NotImplementedException();
        public void UpdateOwnerApplication(OwnerApplication application) => throw new NotImplementedException();
        public Task AddVerificationRequestAsync(VerificationRequest request, CancellationToken cancellationToken = default) => throw new NotImplementedException();
        public void UpdateVerificationRequest(VerificationRequest request) => throw new NotImplementedException();
        public Task<VerificationRequest?> GetVerificationRequestByIdAsync(long id, CancellationToken cancellationToken = default) => throw new NotImplementedException();
        public Task<VerificationRequest?> GetLatestNationalIdVerificationByUserIdAsync(long userId, CancellationToken cancellationToken = default) => throw new NotImplementedException();
        public Task<List<VerificationRequest>> GetVerificationRequestsByUserIdAsync(long userId, CancellationToken cancellationToken = default) => throw new NotImplementedException();
        public Task<(List<NationalIdVerificationListItem> Items, int TotalCount)> GetNationalIdVerificationsPagedAsync(string? status, string? keyword, int page, int pageSize, CancellationToken cancellationToken = default) => throw new NotImplementedException();
        public Task<NationalIdVerificationDetailDto?> GetNationalIdVerificationDetailAsync(long id, CancellationToken cancellationToken = default) => throw new NotImplementedException();
        public Task<(List<AdminUserListItem> Items, int TotalCount)> GetAdminUserListAsync(string? keyword, string? sortBy, string? role, string? status, bool? isOnline, int page, int pageSize, CancellationToken cancellationToken = default) => throw new NotImplementedException();
        public Task<OwnerApplication?> GetOwnerApplicationByIdAsync(long id, CancellationToken cancellationToken = default) => throw new NotImplementedException();
        public Task<List<StaffOwnerApplicationQueryResult>> GetOwnerApplicationsByFilterAsync(string? status, string? keyword, DateTime? fromDate, DateTime? toDate, CancellationToken cancellationToken = default) => throw new NotImplementedException();
        public Task<OwnerApplicationCurrentData?> GetOwnerApplicationCurrentDataAsync(long userId, CancellationToken cancellationToken = default) => throw new NotImplementedException();
        public Task<List<User>> GetUsersByRoleAsync(IEnumerable<string> roles, CancellationToken cancellationToken = default) => throw new NotImplementedException();
        public Task<List<User>> GetAllActiveUsersAsync(CancellationToken cancellationToken = default) => throw new NotImplementedException();
        public Task<List<User>> GetUsersByIdsAsync(IEnumerable<long> ids, CancellationToken cancellationToken = default) => throw new NotImplementedException();
    }

    private sealed class ThrowingPayOsService : IPayOsService
    {
        public Task<PayoutResult> CreatePayoutAsync(CreatePayoutInput input) => throw new NotImplementedException();
        public Task<PaymentLinkResult> CreatePaymentLinkAsync(CreatePaymentLinkInput input) => throw new NotImplementedException();
        public Task<PaymentLinkInfo> GetPaymentLinkInfoAsync(long orderCode) => throw new NotImplementedException();
        public Task CancelPaymentLinkAsync(long orderCode, string reason) => throw new NotImplementedException();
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

    private static (BookingWalletService Service, AppDbContext Ctx) CreateService(string dbName, bool queuePayout = false, AppDbContext? database = null)
    {
        var ctx = database ?? CreateContext(dbName);
        var disputeRepo = new DisputeRepository(ctx);
        var platformWallet = new MoveVN.Application.Modules.Payments.Services.PlatformWalletService(
            new WalletRepository(ctx),
            disputeRepo,
            NullLogger<MoveVN.Application.Modules.Payments.Services.PlatformWalletService>.Instance,
            new NoopAuditLogService());
        var service = new BookingWalletService(
            new WalletRepository(ctx),
            new PaymentRepository(ctx),
            disputeRepo,
            new ThrowingUserRepository { BankProfile = queuePayout ? new OwnerProfile
                { UserId = OwnerId, BankName = "VIETCOMBANK", BankAccountNumber = "123456789" } : null },
            new ThrowingPayOsService(),
            new BookingRepository(ctx),
            platformWallet,
            new FakeSettleLockService(),
            NullLogger<BookingWalletService>.Instance,
            new NoopAuditLogService(),
            queuePayout ? new WithdrawalRepository(ctx) : null);
        return (service, ctx);
    }

    [Fact]
    public async Task AutoPayout_QueuesReservedWithdrawalExactlyOnce_WithoutBankCall()
    {
        var (service, ctx) = CreateService(Guid.NewGuid().ToString(), queuePayout: true);
        var booking = await SeedDepositPaidBookingAsync(ctx, DateTime.UtcNow.AddDays(5));
        ctx.Wallets.Add(new Wallet { UserId = OwnerId, Balance = 450_000m });
        await ctx.SaveChangesAsync();
        // ThrowingPayOsService makes any bank call fail this test.
        await service.AutoPayoutToOwnerAsync(booking, 450_000m);
        await ctx.SaveChangesAsync();
        await service.AutoPayoutToOwnerAsync(booking, 450_000m);
        await ctx.SaveChangesAsync();
        var request = await ctx.WithdrawalRequests.SingleAsync();
        request.Status.Should().Be("Pending");
        request.Amount.Should().Be(450_000m);
        request.WalletTransactionId.Should().BeGreaterThan(0);
        var tx = await ctx.WalletTransactions.SingleAsync();
        tx.Id.Should().Be(request.WalletTransactionId);
        tx.Status.Should().Be("Pending");
        tx.Amount.Should().Be(-450_000m);
        ctx.Wallets.Single(w => w.UserId == OwnerId).Balance.Should().Be(0m);
    }

    [Fact]
    public async Task PaidDeposit_UsesOnlyHeldEscrow_ExcludingReturnedOrSettledReceipts()
    {
        var (service, ctx) = CreateService(Guid.NewGuid().ToString());
        var booking = await SeedDepositPaidBookingAsync(ctx, DateTime.UtcNow.AddDays(5));
        booking.EscrowAmount = 200_000m;
        await ctx.SaveChangesAsync();
        (await service.GetPaidDepositAmountAsync(booking.Id)).Should().Be(200_000m);
        booking.EscrowStatus = "Released";
        booking.EscrowSettledAt = DateTime.UtcNow;
        await ctx.SaveChangesAsync();
        (await service.GetPaidDepositAmountAsync(booking.Id)).Should().Be(0m);
    }

    [Fact]
    public async Task Completion_WithZeroEscrow_CannotReleaseQuotedDeposit()
    {
        var (service, ctx) = CreateService(Guid.NewGuid().ToString());
        var booking = await SeedDepositPaidBookingAsync(ctx, DateTime.UtcNow.AddDays(5));
        booking.Status = "Completed";
        booking.EscrowAmount = 0m;
        await ctx.SaveChangesAsync();
        await Assert.ThrowsAsync<MoveVN.Application.Common.Exceptions.ValidationException>(() =>
            service.ReleaseCompletedEscrowAsync(booking, DateTime.UtcNow));
        ctx.WalletTransactions.Should().BeEmpty();
        booking.EscrowStatus.Should().Be("Held");
    }

    private static async Task<Booking> SeedDepositPaidBookingAsync(AppDbContext ctx, DateTime startDate)
    {
        ctx.Users.AddRange(
            new User { Id = CustomerId, Email = "customer@test.com", FullName = "Customer" },
            new User { Id = OwnerId, Email = "owner@test.com", FullName = "Owner" });
        await ctx.SaveChangesAsync();

        if (ctx.Database.IsNpgsql()) await BookingPostgresFixture.SeedApprovedVehicleAsync(ctx, 91, OwnerId);
        await ctx.Wallets.AddAsync(new Wallet { UserId = CustomerId, Balance = 100_000m });
        await ctx.SaveChangesAsync();

        var booking = new Booking
        {
            BookingCode = "BK-OVERDUE-001",
            CustomerId = CustomerId,
            OwnerId = OwnerId,
            VehicleId = ctx.Database.IsNpgsql() ? 91 : 0,
            StartDate = startDate,
            EndDate = startDate.AddDays(5),
            TotalDays = 5,
            DepositAmount = 500_000m,
            EscrowAmount = 500_000m,
            EscrowStatus = "Held",
            Status = "DepositPaid",
            PlatformFee = 50_000m,
            CreatedAt = startDate.AddDays(-10),
            UpdatedAt = startDate.AddDays(-10),
        };
        ctx.Bookings.Add(booking);
        await ctx.SaveChangesAsync();

        ctx.Payments.Add(new Payment
        {
            BookingId = booking.Id,
            PayerId = CustomerId,
            Type = "BookingDeposit",
            Amount = 500_000m,
            Gateway = "PayOS",
            Status = PaymentStatus.Paid,
            IdempotencyKey = Guid.NewGuid().ToString(),
            CreatedAt = startDate.AddDays(-9),
        });
        await ctx.SaveChangesAsync();

        return booking;
    }

    [Fact]
    public void BuildContractOverdueQuote_WhenStartDatePassed_ReturnsFullRefund()
    {
        var (service, _) = CreateService("wallet-overdue-quote");
        var now = DateTime.UtcNow;
        var booking = new Booking { Id = 1, StartDate = now.AddDays(-1) };

        var quote = service.BuildContractOverdueQuote(booking, 500_000m, now);

        quote.RefundPercent.Should().Be(100);
        quote.RefundAmount.Should().Be(500_000m);
        quote.ForfeitedAmount.Should().Be(0m);
        quote.CanCancel.Should().BeTrue();
        quote.HasPaidDeposit.Should().BeTrue();
    }

    [Fact]
    public void BuildContractOverdueQuote_WhenNoDepositPaid_HasNoRefund()
    {
        var (service, _) = CreateService("wallet-overdue-quote-unpaid");
        var now = DateTime.UtcNow;
        var booking = new Booking { Id = 2, StartDate = now.AddDays(-1) };

        var quote = service.BuildContractOverdueQuote(booking, 0m, now);

        quote.HasPaidDeposit.Should().BeFalse();
        quote.RefundPercent.Should().Be(100);
        quote.RefundAmount.Should().Be(0m);
        quote.ForfeitedAmount.Should().Be(0m);
    }

    [Fact]
    public void BuildCancellationQuote_AtOrAfterStartDate_ReturnsZeroPercent_SoOverduePathMustNotReuseIt()
    {
        // Guard documenting the old bug: at overdue time now >= StartDate, so the
        // day-based policy always yields 0% refund — the overdue path must branch.
        var (service, _) = CreateService("wallet-policy-zero-guard");
        var now = DateTime.UtcNow;
        var booking = new Booking { Id = 3, Status = "DepositPaid", StartDate = now.AddMinutes(-5), DepositAmount = 500_000m };

        var quote = service.BuildCancellationQuote(booking, 500_000m, now);

        quote.CanCancel.Should().BeFalse();
        quote.RefundPercent.Should().Be(0);
        quote.RefundAmount.Should().Be(0m);
        quote.ForfeitedAmount.Should().Be(500_000m);
    }

    [Fact]
    public async Task ApplyCancellationWalletSettlementAsync_WithContractOverdueQuote_CreditsFullDepositAndRefundsPayment()
    {        var (service, ctx) = CreateService("wallet-overdue-settle");
        var now = DateTime.UtcNow;
        var booking = await SeedDepositPaidBookingAsync(ctx, now.AddDays(-1));
        var quote = service.BuildContractOverdueQuote(booking, 500_000m, now);

        await service.ApplyCancellationWalletSettlementAsync(booking, quote, now, default, "ContractOverdue");
        await ctx.SaveChangesAsync();

        var customerWallet = ctx.Wallets.Single(w => w.UserId == CustomerId);
        customerWallet.Balance.Should().Be(600_000m);
        customerWallet.TotalSpent.Should().Be(0m);

        var refundTx = ctx.WalletTransactions.Single(t => t.Type == WalletTransactionType.Refund);
        refundTx.Amount.Should().Be(500_000m);
        refundTx.IdempotencyKey.Should().Be($"booking_cancellation_refund_{booking.Id}");

        ctx.WalletTransactions.Should().NotContain(t => t.Type == "BookingEarning");
        ctx.WalletTransactions.Should().NotContain(t => t.Type == WalletTransactionType.PlatformFeeRevenue);

        var payment = ctx.Payments.Single();
        payment.RefundedAmount.Should().Be(500_000m);
        payment.Status.Should().Be(PaymentStatus.Refunded);

        booking.CancellationRefundAmount.Should().Be(500_000m);
        booking.CancellationForfeitedAmount.Should().Be(0m);
        booking.CancellationOwnerCompensation.Should().Be(0m);
        booking.CancellationPlatformFee.Should().Be(0m);
        booking.EscrowStatus.Should().Be("Refunded");
        booking.CancellationSource.Should().Be("ContractOverdue");
    }

    [Fact]
    public async Task ApplyCancellationWalletSettlementAsync_WithOverdueQuote_IsIdempotent()
    {
        var (service, ctx) = CreateService("wallet-overdue-idem");
        var now = DateTime.UtcNow;
        var booking = await SeedDepositPaidBookingAsync(ctx, now.AddDays(-1));
        var quote = service.BuildContractOverdueQuote(booking, 500_000m, now);

        await service.ApplyCancellationWalletSettlementAsync(booking, quote, now, default, "ContractOverdue");
        await ctx.SaveChangesAsync();
        await service.ApplyCancellationWalletSettlementAsync(booking, quote, now, default, "ContractOverdue");
        await ctx.SaveChangesAsync();

        var customerWallet = ctx.Wallets.Single(w => w.UserId == CustomerId);
        customerWallet.Balance.Should().Be(600_000m);
        ctx.WalletTransactions.Count(t => t.Type == WalletTransactionType.Refund).Should().Be(1);
    }

    [Fact]
    public async Task TransferBetweenUsersAsync_WhenPayerWalletInsufficient_ReturnsZeroAndNoTransactions()
    {
        var (service, ctx) = CreateService("wallet-transfer-insufficient");
        await ctx.Wallets.AddRangeAsync(
            new Wallet { UserId = CustomerId, Balance = 30_000m, TotalSpent = 0m },
            new Wallet { UserId = OwnerId, Balance = 0m });
        await ctx.SaveChangesAsync();

        var booking = new Booking { BookingCode = "BK-TRANSFER-001", CustomerId = CustomerId, OwnerId = OwnerId, Status = "Completed" };

        var transferred = await service.TransferBetweenUsersAsync(
            booking, 50_000m, CustomerId, OwnerId, WalletTransactionType.Penalty,
            "booking_late_return_fee_demo", "Phạt trả xe trễ", DateTime.UtcNow);

        transferred.Should().Be(0m);
        ctx.WalletTransactions.Should().BeEmpty();
        ctx.Wallets.Single(w => w.UserId == CustomerId).Balance.Should().Be(30_000m);
    }

    [Fact]
    public async Task TransferBetweenUsersAsync_WhenSufficient_DebitsPayerAndCreditsPayee()
    {
        var (service, ctx) = CreateService("wallet-transfer-success");
        await ctx.Wallets.AddRangeAsync(
            new Wallet { UserId = CustomerId, Balance = 100_000m, TotalSpent = 0m },
            new Wallet { UserId = OwnerId, Balance = 0m });
        await ctx.SaveChangesAsync();

        var booking = new Booking { BookingCode = "BK-TRANSFER-002", CustomerId = CustomerId, OwnerId = OwnerId, Status = "Completed" };
        var occurredAt = DateTime.UtcNow;

        var transferred = await service.TransferBetweenUsersAsync(
            booking, 60_000m, CustomerId, OwnerId, WalletTransactionType.Penalty,
            "booking_late_return_fee_demo", "Phạt trả xe trễ", occurredAt);
        await ctx.SaveChangesAsync();

        transferred.Should().Be(60_000m);
        var payer = ctx.Wallets.Single(w => w.UserId == CustomerId);
        payer.Balance.Should().Be(40_000m);
        payer.TotalSpent.Should().Be(60_000m);
        var payee = ctx.Wallets.Single(w => w.UserId == OwnerId);
        payee.Balance.Should().Be(60_000m);
        payee.TotalEarned.Should().Be(60_000m);

        var txs = ctx.WalletTransactions.Where(t => t.ReferenceId == booking.Id).ToList();
        txs.Should().HaveCount(2);
        txs.Should().Contain(t => t.IdempotencyKey == "booking_late_return_fee_demo_debit" && t.Amount == -60_000m);
        txs.Should().Contain(t => t.IdempotencyKey == "booking_late_return_fee_demo_credit" && t.Amount == 60_000m);
        // Note phải ghi tên đối tác, không lộ userId nội bộ.
        txs.Single(t => t.IdempotencyKey == "booking_late_return_fee_demo_debit").Note
            .Should().Be($"Phạt trả xe trễ (chuyển cho Người dùng {OwnerId})");
        txs.Single(t => t.IdempotencyKey == "booking_late_return_fee_demo_credit").Note
            .Should().Be($"Phạt trả xe trễ (nhận từ Người dùng {CustomerId})");
    }

    [Fact]
    public async Task TransferBetweenUsersAsync_IsIdempotent_SecondCallReturnsZero()
    {
        var (service, ctx) = CreateService("wallet-transfer-idem");
        await ctx.Wallets.AddRangeAsync(
            new Wallet { UserId = CustomerId, Balance = 100_000m, TotalSpent = 0m },
            new Wallet { UserId = OwnerId, Balance = 0m });
        await ctx.SaveChangesAsync();

        var booking = new Booking { BookingCode = "BK-TRANSFER-003", CustomerId = CustomerId, OwnerId = OwnerId, Status = "Completed" };

        var first = await service.TransferBetweenUsersAsync(
            booking, 40_000m, CustomerId, OwnerId, WalletTransactionType.Penalty,
            "booking_late_return_fee_demo", "Phạt trả xe trễ", DateTime.UtcNow);
        await ctx.SaveChangesAsync();
        var second = await service.TransferBetweenUsersAsync(
            booking, 40_000m, CustomerId, OwnerId, WalletTransactionType.Penalty,
            "booking_late_return_fee_demo", "Phạt trả xe trễ", DateTime.UtcNow);
        await ctx.SaveChangesAsync();

        first.Should().Be(40_000m);
        second.Should().Be(0m);
        ctx.Wallets.Single(w => w.UserId == CustomerId).Balance.Should().Be(60_000m);
        ctx.WalletTransactions.Count(t => t.ReferenceId == booking.Id).Should().Be(2);
    }
}
