using System.Text.Json;
using ClosedXML.Excel;
using FluentAssertions;
using Microsoft.EntityFrameworkCore;
using MoveVN.Application.Modules.Bookings.DTOs;
using MoveVN.Domain.Entities;
using MoveVN.Domain.Enums;
using MoveVN.Infrastructure.Persistence.Repositories.Bookings;

namespace MoveVN.Tests;

public partial class OwnerAnalyticsTests
{
    [Fact]
    public async Task Receipts_KeepLedgerHistory_WhileOwnerRankingsAndExcelUseCompletedTripRevenue()
    {
        await using var fx = await Fixture.Create();
        fx.Db.AuditLogs.AddRange(new[] { new BookingDirectReceipt { BookingId = 6, ConfirmedBy = 10, Amount = 1100, TotalReceivedAfter = 1100, IdempotencyKey = "direct", CreatedAt = Utc("2026-10-02") },
            new BookingDirectReceipt { BookingId = 6, ConfirmedBy = 10, Amount = -200, TotalReceivedAfter = 800, IdempotencyKey = "correction", CreatedAt = Utc("2026-10-04") },
            new BookingDirectReceipt { BookingId = 99, ConfirmedBy = 11, Amount = 90000, IdempotencyKey = "foreign", CreatedAt = Utc("2026-10-04") } }.Select(FinanceAudit));
        fx.Db.AuditLogs.AddRange(new[] { new BookingSurchargeReceipt { BookingId = 6, Amount = 300, SourceKey = "external", CreatedAt = Utc("2026-09-30") },
            new BookingSurchargeReceipt { BookingId = 6, Amount = -50, SourceKey = "external-refund", CreatedAt = Utc("2026-10-05") },
            new BookingSurchargeReceipt { BookingId = 1, Type = "WalletSurchargeAdjustment", Amount = -20, SourceKey = "wallet-refund", CreatedAt = Utc("2026-10-05") } }.Select(FinanceAudit));
        fx.Db.WalletTransactions.Add(new() { WalletId = 1, ReferenceId = 1, Type = WalletTransactionType.Penalty, Amount = 100, Status = "Completed", IdempotencyKey = "surcharge", CreatedAt = Utc("2026-10-03") });
        await fx.Db.SaveChangesAsync();
        var result = await fx.Service.GetAsync(10, Query());
        result.Summary.WalletIncome.Should().Be(755); result.Summary.WalletSurchargeIncome.Should().Be(80);
        result.Summary.DirectRentalIncome.Should().Be(900); result.Summary.ExternalSurchargeIncome.Should().Be(-50);
        result.Summary.TotalReceived.Should().Be(1605); result.PreviousSummary.ExternalSurchargeIncome.Should().Be(300);
        result.Trend.Sum(x => x.TotalReceived).Should().Be(1605); result.Vehicles.Items.Sum(x => x.TotalReceived).Should().Be(1605);
        result.TopIncomeVehicles[0].VehicleId.Should().Be(1); // Vehicle 2's receipt belongs to a trip completed in the prior period.
        result.Vehicles.Items[0].VehicleId.Should().Be(1);
        result.Summary.Revenue!.AfterFee.Should().Be(6080);
        using var workbook = new XLWorkbook(new MemoryStream(await fx.Service.ExportAsync(10, Query())));
        var summary = workbook.Worksheet("Tổng quan");
        summary.RowsUsed().Single(r => r.Cell(1).GetString() == "Doanh thu chủ xe sau phí (VND)").Cell(2).GetValue<decimal>().Should().Be(6080);
        workbook.Worksheet("Hiệu quả xe").RowsUsed().Skip(1).Sum(r => r.Cell(16).GetValue<decimal>()).Should().Be(6080);
    }

    [Fact]
    public async Task CompletedRevenue_IncludesDirectRentalWithoutReceipt_AndSplitsWalletRentalFromSurcharges()
    {
        await using var fx = await Fixture.Create();
        fx.Db.Bookings.Add(new() { Id = 100, VehicleId = 3, OwnerId = 10, CustomerId = 20, BookingCode = "BK202611276308",
            Status = "Completed", CreatedAt = Utc("2026-09-01"), StartDate = Utc("2026-10-04"), EndDate = Utc("2026-10-05"),
            CompletedAt = Utc("2026-10-05"), TotalAmount = 136500, DepositAmount = 27300, PlatformFee = 13650 });
        fx.Db.WalletTransactions.AddRange(
            new() { WalletId = 1, ReferenceId = 100, Type = WalletTransactionType.BookingEarning, Amount = 13650, Status = "Completed", IdempotencyKey = "sample-rental", CreatedAt = Utc("2026-10-08") },
            new() { WalletId = 1, ReferenceId = 100, Type = WalletTransactionType.Penalty, Amount = 250000, Status = "Completed", IdempotencyKey = "sample-surcharge", CreatedAt = Utc("2026-10-09") });
        await fx.Db.SaveChangesAsync();

        var request = Query(3);
        var report = await fx.Service.GetAsync(10, request);
        var revenue = report.Summary.Revenue!;
        revenue.DirectRental.Should().Be(109200); // No direct-receipt audit is needed for trip revenue.
        revenue.WalletRental.Should().Be(13650);
        revenue.WalletSurcharge.Should().Be(250000);
        revenue.Wallet.Should().Be(263650);
        revenue.ExternalSurcharge.Should().Be(0);
        revenue.AfterFee.Should().Be(372850);
        (revenue.Wallet + revenue.Direct).Should().Be(revenue.AfterFee); // Fees are deducted once.
        report.Summary.WalletIncome.Should().Be(0); // Ledger dates are outside the period and must not change revenue allocation.
        report.Trend.Sum(t => t.Revenue!.AfterFee).Should().Be(372850);
        report.Vehicles.Items.Single().Revenue!.AfterFee.Should().Be(372850);
        (await fx.Service.GetAsync(10, Query())).TopIncomeVehicles[0].VehicleId.Should().Be(3);

        using var workbook = new XLWorkbook(new MemoryStream(await fx.Service.ExportAsync(10, request)));
        workbook.Worksheet("Tổng quan").RowsUsed().Single(r => r.Cell(1).GetString() == "Doanh thu chủ xe sau phí (VND)")
            .Cell(2).GetValue<decimal>().Should().Be(372850);
        workbook.Worksheet("Xu hướng").RowsUsed().Skip(1).Sum(r => r.Cell(11).GetValue<decimal>()).Should().Be(372850);
        workbook.Worksheet("Hiệu quả xe").Cell(2, 16).GetValue<decimal>().Should().Be(372850);
    }

    private static AuditLog FinanceAudit(BookingDirectReceipt receipt) => new() {
        ActorId = receipt.ConfirmedBy, ActorRole = "Owner", Action = BookingFinanceHistory.DirectReceiptAction,
        EntityType = "Booking", EntityId = receipt.BookingId,
        NewValue = JsonSerializer.Serialize(receipt), CreatedAt = receipt.CreatedAt
    };

    private static AuditLog FinanceAudit(BookingSurchargeReceipt receipt) => new() {
        ActorRole = "System", Action = BookingFinanceHistory.SurchargeReceiptAction, EntityType = "Booking", EntityId = receipt.BookingId,
        NewValue = JsonSerializer.Serialize(receipt), CreatedAt = receipt.CreatedAt
    };
}
