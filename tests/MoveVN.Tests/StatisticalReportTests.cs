using System.Text.Json;
using FluentAssertions;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using Microsoft.EntityFrameworkCore;
using MoveVN.Api.Controllers;
using MoveVN.Application.Modules.Reporting.DTOs;
using MoveVN.Application.Modules.Reporting.Interfaces;
using MoveVN.Application.Modules.Reporting.Services;
using MoveVN.Domain.Entities;
using MoveVN.Domain.Enums;
using MoveVN.Infrastructure.Persistence;
using MoveVN.Infrastructure.Services;

namespace MoveVN.Tests;

public class StatisticalReportTests
{
    private static readonly DateTime Now = new(2026, 10, 1, 17, 0, 0, DateTimeKind.Utc);
    private static ReportPeriod Period(string mode = "day") => new(new(2026, 9, 1), new(2026, 9, 2), mode);
    private static AppDbContext Context() => new(new DbContextOptionsBuilder<AppDbContext>()
        .UseInMemoryDatabase(Guid.NewGuid().ToString()).Options);

    [Fact]
    public void PeriodUsesVietnamDaysAndAnEqualImmediatelyPrecedingComparison()
    {
        var period = ReportPeriod.Create(new(), Now);
        period.ToDate.Should().Be(new DateOnly(2026, 10, 2));
        period.Days.Should().Be(30);
        period.StartUtc.Hour.Should().Be(17);
        period.Previous.EndUtc.Should().Be(period.StartUtc);
        period.Previous.Days.Should().Be(period.Days);
        period.Bucket(new(2026, 9, 8)).Should().Be(new DateOnly(2026, 9, 8));
        Period("week").Bucket(new(2026, 9, 8)).Should().Be(new DateOnly(2026, 9, 7));
        Period("month").Bucket(new(2026, 9, 8)).Should().Be(new DateOnly(2026, 9, 1));
    }

    [Theory]
    [InlineData("2026-09-01", null, "day")]
    [InlineData(null, "2026-09-01", "day")]
    [InlineData("2026-09-02", "2026-09-01", "day")]
    [InlineData("2025-01-01", "2026-09-01", "day")]
    [InlineData("2026-09-01", "2026-09-02", "year")]
    [InlineData("2026-09-01", "2026-10-03", "day")]
    [InlineData("0001-01-01", "0001-01-01", "day")]
    [InlineData("9999-12-31", "9999-12-31", "day")]
    public void RejectsInvalidFilters(string? from, string? to, string mode)
    {
        var request = new StatisticalReportRequest { FromDate = from is null ? null : DateOnly.Parse(from), ToDate = to is null ? null : DateOnly.Parse(to), Granularity = mode };
        var action = () => ReportPeriod.Create(request, Now);
        action.Should().Throw<ArgumentException>();
    }

    [Fact]
    public async Task EmptyDatabaseProducesZeroMetricsAndFilledTrendWithoutWrites()
    {
        await using var db = Context();
        var report = await new StatisticalReportService(db).GetAsync(Period());
        report.Summary.BookingsCreated.Should().Be(0);
        report.Summary.CompletionRate.Should().Be(0);
        report.Summary.AverageResolutionHours.Should().BeNull();
        report.Trend.Should().HaveCount(2);
        report.Trend.Should().OnlyContain(x => x.RecordedRevenue == 0 && x.BookingsCreated == 0);
        report.StaffPerformance.Should().BeEmpty();
        db.ChangeTracker.HasChanges().Should().BeFalse();
        var json = JsonSerializer.Serialize(report);
        json.Should().NotContain("\"Previous\":");
    }

    [Fact]
    public async Task RevenueUsesOnlyCompletedLedgerEntriesWithinInclusiveVietnamDates()
    {
        await using var db = Context();
        var period = Period();
        db.WalletTransactions.AddRange(
            Transaction(1, period.StartUtc, 100m),
            Transaction(2, period.EndUtc.AddTicks(-1), 50m),
            Transaction(3, period.EndUtc, 999m),
            Transaction(4, period.StartUtc.AddTicks(-1), 25m),
            Transaction(5, period.StartUtc, 888m, "Pending"),
            Transaction(6, period.StartUtc, 777m, "Completed", WalletTransactionType.TopUp),
            Transaction(7, period.StartUtc, 666m, "Completed", WalletTransactionType.BookingPayment));
        await db.SaveChangesAsync(); db.ChangeTracker.Clear();
        var report = await new StatisticalReportService(db).GetAsync(period);
        report.Summary.RecordedRevenue.Should().Be(150m);
        report.Summary.RevenueTransactions.Should().Be(2);
        report.PreviousSummary.RecordedRevenue.Should().Be(25m);
        report.Trend.Select(x => x.RecordedRevenue).Should().Equal(100m, 50m);
        (await db.WalletTransactions.CountAsync()).Should().Be(7);
        db.ChangeTracker.Entries().Should().BeEmpty();
    }

    [Fact]
    public async Task SeparatesCreationCohortsFromCompletionEventsAndCurrentBacklogs()
    {
        await using var db = Context(); var p = Period();
        db.Bookings.AddRange(
            Booking(1, p.StartUtc, "Completed", 200m),
            Booking(2, p.StartUtc.AddHours(2), "Cancelled", 300m),
            Booking(3, p.StartUtc.AddDays(-10), "Completed", 400m),
            Booking(4, p.EndUtc, "Pending", 999m));
        db.BookingStatusHistory.AddRange(
            new BookingStatusHistory { Id = 1, BookingId = 1, ToStatus = "Completed", CreatedAt = p.StartUtc.AddHours(1) },
            new BookingStatusHistory { Id = 2, BookingId = 1, ToStatus = "Completed", CreatedAt = p.StartUtc.AddHours(3) },
            new BookingStatusHistory { Id = 3, BookingId = 3, ToStatus = "Completed", CreatedAt = p.StartUtc.AddHours(2) });
        await db.SaveChangesAsync(); db.ChangeTracker.Clear();
        var report = await new StatisticalReportService(db).GetAsync(p);
        report.Summary.BookingsCreated.Should().Be(2);
        report.Summary.BookingValue.Should().Be(500m);
        report.Summary.CompletedBookings.Should().Be(1);
        report.Summary.CompletionRate.Should().Be(50m);
        report.Summary.CancellationRate.Should().Be(50m);
        report.Summary.CompletionEvents.Should().Be(2);
        report.Trend.Sum(x => x.CompletionEvents).Should().Be(2);
        report.Snapshot.PendingBookings.Should().Be(1);
        report.VehicleTypes.Should().ContainSingle().Which.Should().Be(new ReportBreakdown("Unknown", 2));
        report.TopVehicles.Should().ContainSingle().Which.CompletedBookingValue.Should().Be(200m);
        db.ChangeTracker.Entries().Should().BeEmpty();
    }

    [Fact]
    public async Task CompletedEventIsNotCountedAgainInALaterPeriod()
    {
        await using var db = Context(); var p = Period();
        db.BookingStatusHistory.AddRange(
            new BookingStatusHistory { Id = 1, BookingId = 10, ToStatus = "Completed", CreatedAt = p.StartUtc.AddDays(-1) },
            new BookingStatusHistory { Id = 2, BookingId = 10, ToStatus = "Completed", CreatedAt = p.StartUtc });
        await db.SaveChangesAsync();
        var report = await new StatisticalReportService(db).GetAsync(p);
        report.Summary.CompletionEvents.Should().Be(0);
        report.PreviousSummary.CompletionEvents.Should().Be(1);
    }

    [Fact]
    public async Task TicketResolutionIncludesOldTicketsAndDoesNotTreatReopenedTicketsAsResolved()
    {
        await using var db = Context(); var p = Period();
        db.Users.Add(new User { Id = 8, Email = "staff@example.test", FullName = "Nhân viên", CreatedAt = p.StartUtc.AddDays(-10) });
        db.SupportTickets.AddRange(
            new SupportTicket { Id = 1, TicketNumber = "T1", Status = "Resolved", AssignedStaffId = 8, CreatedAt = p.StartUtc.AddHours(-10), ResolvedAt = p.StartUtc.AddHours(2) },
            new SupportTicket { Id = 2, TicketNumber = "T2", Status = "Closed", AssignedStaffId = 8, CreatedAt = p.StartUtc, ResolvedAt = p.StartUtc.AddHours(4) },
            new SupportTicket { Id = 3, TicketNumber = "T3", Status = "Open", Priority = "Urgent", CreatedAt = p.StartUtc.AddDays(-50) },
            new SupportTicket { Id = 4, TicketNumber = "T4", Status = "InProgress", AssignedStaffId = 8, CreatedAt = p.StartUtc, ResolvedAt = p.StartUtc.AddHours(1) });
        await db.SaveChangesAsync();
        var report = await new StatisticalReportService(db).GetAsync(p);
        report.Summary.TicketsCreated.Should().Be(2);
        report.Summary.TicketsResolved.Should().Be(2);
        report.Summary.AverageResolutionHours.Should().Be(8m);
        report.Snapshot.OpenTickets.Should().Be(2);
        report.Snapshot.UnassignedTickets.Should().Be(1);
        report.Snapshot.UrgentTickets.Should().Be(1);
        report.StaffPerformance.Should().ContainSingle().Which.Should().Be(new StaffTicketReport(8, "Nhân viên", 2, 1, 2, 8m));
    }

    [Theory]
    [InlineData("week", 2)]
    [InlineData("month", 2)]
    public async Task PartialBucketsExcludeDataOutsideSelectedPeriodAndKeepZeroBuckets(string mode, int expected)
    {
        await using var db = Context();
        var p = new ReportPeriod(new(2026, 8, 31), new(2026, 9, 7), mode);
        db.WalletTransactions.AddRange(Transaction(1, p.StartUtc.AddHours(-1), 999m), Transaction(2, p.StartUtc, 10m), Transaction(3, p.EndUtc.AddHours(-1), 20m), Transaction(4, p.EndUtc, 999m));
        await db.SaveChangesAsync();
        var report = await new StatisticalReportService(db).GetAsync(p);
        report.Trend.Should().HaveCount(expected);
        report.Trend.Sum(x => x.RecordedRevenue).Should().Be(30m);
    }

    [Fact]
    public void CsvEscapesUntrustedNamesQuotesAndNewlinesWithoutLosingNumericValues()
    {
        var report = new StatisticalReportResponse
        {
            Period = Period(), ComparisonPeriod = Period().Previous, Summary = new() { RecordedRevenue = -5m }, PreviousSummary = new(), Snapshot = new(),
            TopVehicles = [new(1, " =HYPERLINK(\"bad\")\nXe", "Car", 1, 1, 50m)],
            StaffPerformance = [new(8, "@SUM(1,1)", 0, 0, 0, null)]
        };
        var csv = StatisticalReportCsv.Render(report);
        csv.Should().Contain("\"' =HYPERLINK(\"\"bad\"\")\nXe\"");
        csv.Should().Contain("\"'@SUM(1,1)\"");
        csv.Should().Contain("\"-5\"");
        csv.Should().NotContain("\"'-5\"");
        csv.Should().Contain("HIỆN TRẠNG TOÀN HỆ THỐNG");
    }

    [Fact]
    public async Task BothEndpointsValidateBeforeCallingTheServiceAndRequireAdminOrStaff()
    {
        var authorization = typeof(StatisticalReportsController).GetCustomAttributes(typeof(AuthorizeAttribute), true).Cast<AuthorizeAttribute>().Single();
        authorization.Roles.Should().Be("Admin,Staff");
        var stub = new NeverCalledService();
        var controller = new StatisticalReportsController(stub);
        var invalid = new StatisticalReportRequest { FromDate = new(2026, 1, 1) };
        (await controller.Get(invalid, default)).Result.Should().BeOfType<BadRequestObjectResult>();
        (await controller.Export(invalid, default)).Should().BeOfType<BadRequestObjectResult>();
        stub.Called.Should().BeFalse();
    }

    private static WalletTransaction Transaction(long id, DateTime date, decimal amount, string status = "Completed", string type = WalletTransactionType.PlatformFeeRevenue)
        => new() { Id = id, WalletId = 1, IdempotencyKey = $"report-{id}", CreatedAt = date, Amount = amount, Status = status, Type = type };
    private static Booking Booking(long id, DateTime date, string status, decimal amount)
        => new() { Id = id, BookingCode = $"REPORT-{id}", VehicleId = 100, OwnerId = 2, CustomerId = 3, CreatedAt = date, UpdatedAt = Now, StartDate = date, EndDate = date.AddDays(2), Status = status, TotalAmount = amount };
    private sealed class NeverCalledService : IStatisticalReportService
    {
        public bool Called { get; private set; }
        public Task<StatisticalReportResponse> GetAsync(ReportPeriod period, CancellationToken cancellationToken = default)
        { Called = true; throw new InvalidOperationException("Invalid requests must not query reports."); }
    }
}
