using FluentAssertions;
using Microsoft.EntityFrameworkCore;
using MoveVN.Application.Common.Exceptions;
using MoveVN.Application.Modules.Bookings.Services;
using MoveVN.Application.Modules.Finance.DTOs;
using MoveVN.Application.Modules.Finance.Services;
using MoveVN.Domain.Entities;
using MoveVN.Domain.Enums;
using MoveVN.Infrastructure.Persistence;
using MoveVN.Infrastructure.Persistence.Repositories;

namespace MoveVN.Tests;

public class FinanceDetailTests
{
    private static readonly DateTime Day = new(2026, 10, 7);
    private static DateTime Utc(string date) => DateTime.Parse(date).ToUniversalTime();
    private static FinanceService Service(AppDbContext db) => new(new FinanceReadRepository(db));
    private static AppDbContext Db()
    {
        var db = new AppDbContext(new DbContextOptionsBuilder<AppDbContext>()
            .UseInMemoryDatabase(Guid.NewGuid().ToString()).Options);
        db.Users.AddRange(new User { Id = 8, FullName = "Chủ xe Duy", Email = "owner@example.invalid" },
            new User { Id = 40, FullName = "Khách Thắng", Email = "customer@example.invalid" });
        db.Wallets.Add(new Wallet { Id = 17, UserId = 8 });
        db.SaveChanges();
        return db;
    }

    private static WalletTransaction Tx(long id, string time, decimal amount, string type = WalletTransactionType.PlatformFeeRevenue,
        string status = "Completed", long? reference = null) => new() {
        Id = id, WalletId = 17, CreatedAt = Utc(time), Amount = amount, Type = type,
        Status = status, IdempotencyKey = $"finance_test_{id}", ReferenceId = reference,
    };

    private static Booking Booking(long id, string status = "Cancelled") => new() {
        Id = id, BookingCode = $"BK-{id}", OwnerId = 8, CustomerId = 40, VehicleId = 91,
        Status = status, UpdatedAt = Utc("2026-10-07T00:00:00Z"),
        CreatedAt = Utc("2026-09-01T00:00:00Z"),
    };

    [Fact]
    public async Task VietnamCalendarDayUsesSameInclusiveBoundaryForSummaryChartAndDetails()
    {
        await using var db = Db();
        db.WalletTransactions.AddRange(
            Tx(1, "2026-10-06T16:59:59Z", 100), Tx(2, "2026-10-06T17:00:00Z", 10),
            Tx(3, "2026-10-07T16:59:59Z", 20), Tx(4, "2026-10-07T17:00:00Z", 200),
            Tx(5, "2026-10-07T00:00:00Z", 999, status: "Pending"));
        await db.SaveChangesAsync();
        var service = Service(db);

        var overview = await service.GetOverviewAsync(Day, Day);
        var report = await service.GetRevenueReportAsync(Day, Day, "day");
        var details = await service.GetDetailsAsync(new() { Kind = "fees", From = Day, To = Day });

        overview.SystemRevenue.Should().Be(30);
        report.TotalPlatformFeeRevenue.Should().Be(30);
        details.TotalAmount.Should().Be(30);
        details.Items.Select(t => t.Id).Should().BeEquivalentTo([2L, 3L]);
        overview.TransactionCount.Should().Be(2);
    }

    [Fact]
    public async Task CancellationRowsUseActualAllocationAndTotalsCoverEveryPage()
    {
        await using var db = Db();
        var partial = Booking(88);
        var split = EscrowSettlementCalculator.ForCancellation(1_000_000m, 50);
        partial.EscrowSettledAt = Utc("2026-10-07T00:00:00Z"); partial.EscrowStatus = "PartiallyForfeited";
        partial.CancellationSource = "Customer"; partial.EscrowAmount = 1_000_000m;
        partial.CancellationRefundAmount = split.RefundAmount; partial.CancellationForfeitedAmount = split.ForfeitedAmount;
        partial.CancellationPlatformFee = split.PlatformFee; partial.CancellationOwnerCompensation = split.OwnerAmount;
        var ownerCancel = Booking(89);
        ownerCancel.EscrowSettledAt = partial.EscrowSettledAt; ownerCancel.EscrowStatus = "Refunded";
        ownerCancel.CancellationSource = "Owner"; ownerCancel.CancellationRefundAmount = 1_000_000m;
        var unpaid = Booking(90);
        unpaid.DepositAmount = 5_000_000m; // Quote chưa thu không được cộng thành cọc thực thu.
        db.Bookings.AddRange(partial, ownerCancel, unpaid);
        var fee = Tx(1, "2026-10-07T00:00:00Z", 50_000, reference: 88);
        fee.IdempotencyKey = "booking_cancel_platform_fee_88";
        db.WalletTransactions.Add(fee);
        await db.SaveChangesAsync();
        var service = Service(db);
        var first = await service.GetDetailsAsync(new() { Kind = "cancellations", From = Day, To = Day, PageSize = 1 });
        var second = await service.GetDetailsAsync(new() { Kind = "cancellations", From = Day, To = Day, PageSize = 1, Page = 2 });
        var all = await service.GetDetailsAsync(new() { Kind = "cancellations", From = Day, To = Day });

        first.Items.Should().HaveCount(1);
        first.TotalCount.Should().Be(3);
        first.TotalAmount.Should().Be(2_000_000);
        first.TotalPlatformFee.Should().Be(50_000);
        first.TotalOwnerAmount.Should().Be(450_000);
        first.TotalRefundAmount.Should().Be(1_500_000);
        second.TotalAmount.Should().Be(first.TotalAmount);
        all.Items.Should().OnlyContain(row => row.Amount == row.PlatformFee + row.OwnerAmount + row.RefundAmount);
        all.Items.Single(row => row.Id == 90).Amount.Should().Be(0);
        all.Items.Single(row => row.Id == 89).PlatformFee.Should().Be(0);
        all.Items.Single(row => row.Id == 88).OwnerName.Should().Be("Chủ xe Duy");
        var overview = await service.GetOverviewAsync(Day, Day);
        overview.CancellationFeeRevenue.Should().Be(50_000);
        overview.CancellationCount.Should().Be(3);
    }

    [Fact]
    public async Task HeldIsCurrentCohortByReceiptDateAndReportsGlobalHeldSeparately()
    {
        await using var db = Db();
        var current = Booking(1, "DepositPaid"); current.EscrowStatus = "Held"; current.EscrowAmount = 150_000;
        current.EscrowHeldAt = Utc("2026-10-07T00:00:00Z");
        var old = Booking(2, "InProgress"); old.EscrowStatus = "Held"; old.EscrowAmount = 200_000;
        old.CreatedAt = Utc("2026-10-07T00:00:00Z"); old.EscrowHeldAt = Utc("2026-09-01T00:00:00Z");
        var settled = Booking(3, "Completed"); settled.EscrowStatus = "Held"; settled.EscrowAmount = 900_000;
        settled.EscrowHeldAt = current.EscrowHeldAt; settled.EscrowSettledAt = current.EscrowHeldAt;
        db.Bookings.AddRange(current, old, settled); await db.SaveChangesAsync();
        var summary = await Service(db).GetOverviewAsync(Day, Day);
        var details = await Service(db).GetDetailsAsync(new() { Kind = "held", From = Day, To = Day });
        summary.HeldAmount.Should().Be(150_000);
        summary.AllHeldAmount.Should().Be(350_000);
        details.TotalAmount.Should().Be(summary.HeldAmount);
        details.Items.Single().BookingId.Should().Be(1);
    }

    [Fact]
    public async Task PayoutUsesCompletionDateAndNeverCountsPendingOrReversedTransfers()
    {
        await using var db = Db();
        db.WithdrawalRequests.AddRange(
            new WithdrawalRequest { Id = 999, UserId = 8, Amount = 500, Status = "Completed", CreatedAt = Utc("2026-09-01T00:00:00Z"), ProcessedAt = Utc("2026-10-06T17:00:00Z") },
            new WithdrawalRequest { Id = 1000, UserId = 8, Amount = 999, Status = "Approved", CreatedAt = Utc("2026-10-07T00:00:00Z") },
            new WithdrawalRequest { Id = 1001, UserId = 8, Amount = 999, Status = "Reversed", ProcessedAt = Utc("2026-10-07T00:00:00Z") },
            new WithdrawalRequest { Id = 1002, UserId = 8, Amount = 999, Status = "Completed", ProcessedAt = Utc("2026-10-07T17:00:00Z") });
        await db.SaveChangesAsync();
        var service = Service(db);
        var summary = await service.GetOverviewAsync(Day, Day);
        var details = await service.GetDetailsAsync(new() { Kind = "payouts", From = Day, To = Day });
        summary.PaidOutAmount.Should().Be(500);
        details.TotalAmount.Should().Be(500);
        details.Items.Single().WithdrawalId.Should().Be(999);
        (await service.GetRevenueReportAsync(Day, Day, "day")).TotalWithdrawalsPaid.Should().Be(500);
    }

    [Fact]
    public async Task PayoutSearchAndPaginationKeepFilteredTotalsAndSeparateBankPaymentsFromAllocations()
    {
        await using var db = Db();
        db.WithdrawalRequests.AddRange(
            new WithdrawalRequest { Id = 999, UserId = 8, Amount = 500, Status = "Completed", ProcessedAt = Utc("2026-10-07T00:00:00Z") },
            new WithdrawalRequest { Id = 1000, UserId = 8, Amount = 300, Status = "Completed", ProcessedAt = Utc("2026-10-07T01:00:00Z") },
            new WithdrawalRequest { Id = 1001, UserId = 40, Amount = 999, Status = "Completed", ProcessedAt = Utc("2026-10-07T02:00:00Z") },
            new WithdrawalRequest { Id = 1002, UserId = 8, Amount = 999, Status = "Approved", CreatedAt = Utc("2026-10-07T00:00:00Z") });
        await db.SaveChangesAsync();
        var service = Service(db);
        var first = await service.GetDetailsAsync(new() { Kind = "payouts", From = Day, To = Day, Keyword = "Duy", PageSize = 1 });
        var second = await service.GetDetailsAsync(new() { Kind = "payouts", From = Day, To = Day, Keyword = "Duy", PageSize = 1, Page = 2 });
        first.TotalCount.Should().Be(2); first.TotalAmount.Should().Be(800);
        first.Items.Single().WithdrawalId.Should().Be(1000); second.Items.Single().WithdrawalId.Should().Be(999);
        second.TotalAmount.Should().Be(first.TotalAmount);
        first.TotalPlatformFee.Should().Be(0); first.TotalOwnerAmount.Should().Be(0); first.TotalRefundAmount.Should().Be(0);
        var byId = await service.GetDetailsAsync(new() { Kind = "payouts", From = Day, To = Day, Keyword = "999" });
        byId.TotalCount.Should().Be(1); byId.TotalAmount.Should().Be(500);
        byId.Items.Single().UserName.Should().Be("Chủ xe Duy");
        var noMatch = await service.GetDetailsAsync(new() { Kind = "payouts", From = Day, To = Day, Keyword = "BK-88" });
        noMatch.Items.Should().BeEmpty(); noMatch.TotalCount.Should().Be(0); noMatch.TotalAmount.Should().Be(0);
    }

    [Fact]
    public async Task WalletLedgerPreservesSignsAndDoesNotTreatPaymentReferenceAsBookingId()
    {
        await using var db = Db();
        db.Bookings.Add(Booking(88));
        db.WalletTransactions.AddRange(Tx(1, "2026-10-07T00:00:00Z", 500, WalletTransactionType.TopUp, reference: 88),
            Tx(2, "2026-10-07T00:00:00Z", -200, WalletTransactionType.BookingPayment, reference: 88),
            Tx(3, "2026-10-07T00:00:00Z", 150, WalletTransactionType.BookingEarning, reference: 88));
        await db.SaveChangesAsync();
        var service = Service(db);
        var entries = await service.GetDetailsAsync(new() { Kind = "transactions", From = Day, To = Day });
        entries.TotalAmount.Should().Be(850); // Tổng bút toán tuyệt đối, không phải tiền vào ngân hàng.
        entries.Items.Single(t => t.Id == 1).BookingId.Should().BeNull();
        entries.Items.Single(t => t.Id == 2).BookingId.Should().Be(88);
        entries.Items.Single(t => t.Id == 2).Amount.Should().Be(-200);
        entries.Items.Should().OnlyContain(t => t.UserId == 8 && t.WalletId == 17);
        var overview = await service.GetOverviewAsync(Day, Day);
        overview.SystemRevenue.Should().Be(0);
        overview.OwnerEarnings.Should().Be(150);
        overview.TransactionVolume.Should().Be(entries.TotalAmount);
    }

    [Theory]
    [InlineData("month", 12)]
    [InlineData("quarter", 4)]
    [InlineData("year", 1)]
    public async Task FullVietnamYearIncludesLocalNewYearAndSupportsAllCalendarBuckets(string mode, int count)
    {
        await using var db = Db();
        db.WalletTransactions.AddRange(Tx(1, "2025-12-31T17:00:00Z", 100), Tx(2, "2026-10-07T00:00:00Z", 200),
            Tx(3, "2026-12-31T17:00:00Z", 999));
        await db.SaveChangesAsync();
        var report = await Service(db).GetRevenueReportAsync(new(2026, 1, 1), new(2026, 12, 31), mode);
        report.Points.Should().HaveCount(count);
        report.TotalPlatformFeeRevenue.Should().Be(300);
        report.Points.First().Period.Should().Be("2026-01-01");
    }

    [Fact]
    public async Task WeekBoundaryIsMondayInVietnam()
    {
        await using var db = Db();
        db.WalletTransactions.AddRange(Tx(1, "2026-10-11T16:59:59Z", 100), Tx(2, "2026-10-11T17:00:00Z", 200));
        await db.SaveChangesAsync();
        var report = await Service(db).GetRevenueReportAsync(new(2026, 10, 11), new(2026, 10, 12), "week");
        report.Points.Select(p => p.Period).Should().Equal("2026-10-05", "2026-10-12");
        report.Points.Select(p => p.PlatformFeeRevenue).Should().Equal(100m, 200m);
    }

    [Fact]
    public async Task SearchAndTypeFilterShareTheSameTotalAndRejectInvalidDateRanges()
    {
        await using var db = Db();
        db.WalletTransactions.AddRange(Tx(1, "2026-10-07T00:00:00Z", 100, WalletTransactionType.Refund),
            Tx(2, "2026-10-07T00:00:00Z", 200, WalletTransactionType.TopUp));
        await db.SaveChangesAsync();
        var service = Service(db);
        var result = await service.GetDetailsAsync(new() { Kind = "transactions", From = Day, To = Day, Keyword = "Chủ xe Duy", TransactionType = "Refund", Page = 0 });
        result.Page.Should().Be(1); result.TotalCount.Should().Be(1); result.TotalAmount.Should().Be(100);
        await Assert.ThrowsAsync<ValidationException>(() => service.GetOverviewAsync(Day, Day.AddDays(-1)));
        await Assert.ThrowsAsync<ValidationException>(() => service.GetRevenueReportAsync(Day.AddYears(-11), Day, "year"));
        await Assert.ThrowsAsync<ValidationException>(() => service.GetDetailsAsync(new() { Kind = "invalid" }));
    }
}
