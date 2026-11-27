using FluentAssertions;
using Microsoft.EntityFrameworkCore;
using MoveVN.Application.Modules.Reporting.DTOs;
using MoveVN.Application.Modules.Reporting.Services;
using MoveVN.Domain.Entities;
using MoveVN.Domain.Enums;
using MoveVN.Infrastructure.Persistence;
using MoveVN.Infrastructure.Services;

namespace MoveVN.Tests;

public class BookingFinancialReportTests
{
    private static AppDbContext Context() => new(new DbContextOptionsBuilder<AppDbContext>()
        .UseInMemoryDatabase(Guid.NewGuid().ToString()).Options);

    [Fact]
    public async Task PlansExcludeCancelledButActualCollectionsKeepRefundsAndIgnoreUnpaidLinks()
    {
        await using var db = Context();
        db.Bookings.AddRange(
            new Booking { Id = 1, Status = "Confirmed", TotalAmount = 1000, DepositAmount = 300, SecurityDepositAmount = 2000,
                PlatformFee = 100, DeliveryFee = 50, PromotionDiscount = 150, EscrowAmount = 350, EscrowStatus = "Held" },
            new Booking { Id = 2, Status = "Cancelled", TotalAmount = 800, DepositAmount = 240, SecurityDepositAmount = 9999, EscrowStatus = "Refunded", EscrowAmount = 240 },
            new Booking { Id = 3, Status = "Rejected", TotalAmount = 9999, DepositAmount = 9000 });
        db.Payments.AddRange(
            Payment(1, 1, 300, "Paid"), Payment(2, 1, 50, "PartiallyRefunded", refund: 10),
            Payment(3, 2, 240, "Refunded"), Payment(4, 1, 9999, "Pending"),
            Payment(5, 1, 9999, "Failed"), Payment(6, 1, 9999, "Paid", "TopUp"),
            Payment(7, 99, 9999, "Paid"), Payment(8, 1, 20, "PartiallyRefunded", refund: 100),
            Payment(9, 1, 30, "Paid", "BookingDepositTopUp"), Payment(10, 1, 40, "Paid", "BookingBalance"));
        await db.SaveChangesAsync(); db.ChangeTracker.Clear();
        var reader = new BookingFinancialReportReader(db);
        var f = await reader.TotalsAsync(db.Bookings.AsNoTracking(), default);
        f.BookingValue.Should().Be(1000); f.DepositRequired.Should().Be(300); f.DirectPaymentPlanned.Should().Be(700);
        f.SecurityDeposit.Should().Be(2000); f.PlatformFeePlanned.Should().Be(100);
        f.DeliveryFee.Should().Be(50); f.PromotionDiscount.Should().Be(150); f.EscrowHeld.Should().Be(350);
        f.OnlineCollected.Should().Be(680); f.OnlineRefunded.Should().Be(270); f.OnlineNet.Should().Be(410);
        var rows = await reader.RowsAsync(db.Bookings.AsNoTracking().Where(b => b.Id == 2), default);
        rows[2].BookingValue.Should().Be(800); rows[2].OnlineCollected.Should().Be(240); rows[2].OnlineNet.Should().Be(0);
        db.ChangeTracker.Entries().Should().BeEmpty();
    }

    [Fact]
    public async Task LedgerAvoidsSubsidyDoubleCountingAndUnrelatedFeeReferenceCollisions()
    {
        await using var db = Context();
        db.Bookings.Add(new Booking { Id = 1, OwnerId = 10, TotalAmount = 1000, DepositAmount = 300 });
        db.Wallets.AddRange(new Wallet { Id = 1, UserId = 10 }, new Wallet { Id = 2, UserId = 99 });
        db.WalletTransactions.AddRange(
            Entry(1, 2, "PlatformFeeRevenue", 100, "booking_platform_fee_1"),
            Entry(2, 2, "PlatformFeeRevenue", 20, "booking_cancel_platform_fee_1"),
            Entry(3, 2, "PlatformFeeRevenue", 5, "fee_receivable_revenue_1_recovery"),
            Entry(4, 2, "PlatformFeeRevenue", 9999, "dispute_penalty_1"),
            Entry(5, 1, "BookingEarning", 200, "booking_escrow_owner_release_1"),
            Entry(6, 1, "BookingEarningReversal", -30, "reversal_1"),
            Entry(7, 1, "SponsorSubsidy", 50, "sponsor_credit_1"),
            Entry(8, 2, "SponsorSubsidy", -50, "sponsor_debit_1"),
            Entry(9, 2, "BookingEarning", 9999, "wrong_owner"),
            Entry(10, 1, "BookingEarning", 9999, "pending", "Pending"));
        db.BookingSurcharges.AddRange(
            Surcharge(1, "Charged", 30), Surcharge(2, "PaidExternal", 20), Surcharge(3, "Unpaid", 10),
            Surcharge(4, "ExternalPending", 15), Surcharge(5, "Waived", 9999), Surcharge(6, "PendingConfirmation", 9999));
        await db.SaveChangesAsync(); db.ChangeTracker.Clear();
        var reader = new BookingFinancialReportReader(db);
        var totals = await reader.TotalsAsync(db.Bookings.AsNoTracking(), default);
        totals.PlatformFeeRecorded.Should().Be(125); totals.OwnerWalletNet.Should().Be(170); totals.SponsorSubsidy.Should().Be(50);
        totals.Surcharges.Should().Be(75); totals.SurchargesPaid.Should().Be(50); totals.SurchargesOutstanding.Should().Be(25);
        var rows = await reader.RowsAsync(db.Bookings.AsNoTracking(), default);
        rows[1].Should().BeEquivalentTo(totals);
        db.ChangeTracker.Entries().Should().BeEmpty();
    }

    [Fact]
    public void AggregatesTranslateToPostgresForBothTotalsAndPerBookingGroups()
    {
        using var db = new AppDbContext(new DbContextOptionsBuilder<AppDbContext>()
            .UseNpgsql("Host=localhost;Database=translation_only;Username=test;Password=test").Options);
        var bookings = db.Bookings.Where(b => b.CreatedAt >= new DateTime(2026, 11, 1, 0, 0, 0, DateTimeKind.Utc));
        var reader = new BookingFinancialReportReader(db);
        BookingFinancialReportReader.ContractTotals(bookings).ToQueryString().Should().Contain("sum(");
        foreach (var sql in new[] {
            BookingFinancialReportReader.PaymentTotals(reader.Payments(bookings).GroupBy(_ => 1L)).ToQueryString(),
            BookingFinancialReportReader.PaymentTotals(reader.Payments(bookings).GroupBy(p => p.BookingId!.Value)).ToQueryString(),
            BookingFinancialReportReader.LedgerTotals(reader.Ledger(bookings).GroupBy(_ => 1L)).ToQueryString(),
            BookingFinancialReportReader.LedgerTotals(reader.Ledger(bookings).GroupBy(t => t.ReferenceId!.Value)).ToQueryString(),
            BookingFinancialReportReader.SurchargeTotals(reader.Surcharges(bookings).GroupBy(_ => 1L)).ToQueryString(),
            BookingFinancialReportReader.SurchargeTotals(reader.Surcharges(bookings).GroupBy(s => s.BookingId)).ToQueryString() })
            sql.Should().Contain("GROUP BY").And.Contain("sum(");
    }

    [Fact]
    public void CsvIncludesFinancialScopeAndSeparateAmounts()
    {
        var period = new ReportPeriod(new(2026, 11, 1), new(2026, 11, 2), "day");
        var csv = StatisticalReportCsv.Render(new() { Period = period, ComparisonPeriod = period.Previous,
            Summary = new(), PreviousSummary = new(), Snapshot = new(), BookingFinancials = new() { DirectPaymentPlanned = 700, OnlineCollected = 300, OnlineRefunded = 50 } });
        csv.Should().Contain(BookingFinancialExport.Scope).And.Contain("\"Trả trực tiếp dự kiến, chưa xác nhận thu (VND)\",\"700\"")
            .And.Contain("\"Tiền online sau hoàn (VND)\",\"250\"");
    }

    private static Payment Payment(long id, long bookingId, decimal amount, string status, string type = "BookingDeposit", decimal refund = 0) =>
        new() { Id = id, BookingId = bookingId, Amount = amount, Status = status, Type = type, RefundedAmount = refund };
    private static WalletTransaction Entry(long id, long wallet, string type, decimal amount, string key, string status = "Completed") =>
        new() { Id = id, WalletId = wallet, ReferenceId = 1, Type = type, Amount = amount, IdempotencyKey = key, Status = status };
    private static BookingSurcharge Surcharge(long id, string status, decimal amount) => new() { Id = id, BookingId = 1, Status = status, Amount = amount };
}
