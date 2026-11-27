using Microsoft.EntityFrameworkCore;
using MoveVN.Domain.Entities;
using MoveVN.Infrastructure.Persistence;
using MoveVN.Infrastructure.Persistence.Repositories;

namespace MoveVN.Tests;

public class DashboardConsistencyTests
{
    private static AppDbContext CreateDb() => new(new DbContextOptionsBuilder<AppDbContext>()
        .UseInMemoryDatabase(Guid.NewGuid().ToString()).Options);

    private static DateTime Utc(int month, int day, int hour = 0, int minute = 0)
        => new(2026, month, day, hour, minute, 0, DateTimeKind.Utc);

    private sealed class Clock(DateTime now) : TimeProvider
    {
        public override DateTimeOffset GetUtcNow() => new(now);
    }

    [Fact]
    public async Task PartialMonthsIncludeLastMonthButExcludeDaysOutsideFilter()
    {
        await using var db = CreateDb();
        db.Bookings.AddRange(
            new Booking { Id = 1, Status = "Completed", CompletedAt = Utc(10, 5), PlatformFee = 900 },
            new Booking { Id = 2, Status = "Completed", CompletedAt = Utc(10, 25), PlatformFee = 20, TotalAmount = 200 },
            new Booking { Id = 3, Status = "Completed", CompletedAt = Utc(11, 3), PlatformFee = 30, TotalAmount = 300 },
            new Booking { Id = 4, Status = "Completed", CompletedAt = Utc(11, 7, 17), PlatformFee = 800 });
        await db.SaveChangesAsync();
        var result = await new AdminDashboardRepository(db).GetStatsAsync(new(2026, 10, 20), new(2026, 11, 7), false, default);
        Assert.Equal(new[] { "10/2026", "11/2026" }, result.RevenueTrend.Select(x => x.Month));
        Assert.Equal(new decimal[] { 20, 30 }, result.RevenueTrend.Select(x => x.Revenue));
        Assert.Equal(50, result.TotalRevenue);
        Assert.Equal(result.TotalRevenue, result.RevenueTrend.Sum(x => x.Revenue));
        Assert.Equal(500, result.RevenueTrend.Sum(x => x.BookingValue));
    }

    [Fact]
    public async Task VietnamDayBoundariesApplyToCountsAndDailyTrend()
    {
        await using var db = CreateDb();
        var start = Utc(11, 6, 17); // Midnight November 7 in Vietnam.
        db.Bookings.AddRange(
            new Booking { Id = 1, CreatedAt = start.AddSeconds(-1), Status = "Pending" },
            new Booking { Id = 2, CreatedAt = start, Status = "Confirmed" },
            new Booking { Id = 3, CreatedAt = start.AddDays(1).AddSeconds(-1), Status = "Returning" },
            new Booking { Id = 4, CreatedAt = start.AddHours(2), Status = "Returned" },
            new Booking { Id = 5, CreatedAt = start.AddDays(1), Status = "Pending" });
        await db.SaveChangesAsync();
        var result = await new AdminDashboardRepository(db, new Clock(start.AddHours(1)))
            .GetStatsAsync(new(2026, 11, 7), new(2026, 11, 7), false, default);
        Assert.Equal(3, result.TotalBookings);
        Assert.Equal(3, result.TodayBookings);
        Assert.Equal(3, result.ActiveBookings);
        var point = Assert.Single(result.BookingTrend);
        Assert.Equal("2026-11-07", point.Date);
        Assert.Equal(3, point.Count);
    }

    [Fact]
    public async Task RevenueUsesCompletionOrFirstCompletedHistoryNeverUpdatedAt()
    {
        await using var db = CreateDb();
        db.Bookings.AddRange(
            new Booking { Id = 1, Status = "Completed", CompletedAt = Utc(10, 10), UpdatedAt = Utc(11, 6), PlatformFee = 10 },
            new Booking { Id = 2, Status = "Completed", UpdatedAt = Utc(11, 6), PlatformFee = 20 },
            new Booking { Id = 3, Status = "Completed", UpdatedAt = Utc(10, 10), PlatformFee = 900 });
        db.BookingStatusHistory.AddRange(
            new BookingStatusHistory { BookingId = 2, ToStatus = "Completed", CreatedAt = Utc(10, 10) },
            new BookingStatusHistory { BookingId = 2, ToStatus = "Completed", CreatedAt = Utc(11, 6) });
        await db.SaveChangesAsync();
        var repo = new AdminDashboardRepository(db);
        var october = await repo.GetStatsAsync(new(2026, 10, 10), new(2026, 10, 10), false, default);
        Assert.Equal(30, october.TotalRevenue);
        Assert.Equal(2, october.TotalCompletedBookings);
        var november = await repo.GetStatsAsync(new(2026, 11, 6), new(2026, 11, 6), false, default);
        Assert.Equal(0, november.TotalRevenue);
    }

    [Fact]
    public async Task OwnerDashboardScopesOwnerAndGroupsByVietnamCompletionMonth()
    {
        await using var db = CreateDb();
        db.Bookings.AddRange(
            new Booking { Id = 1, OwnerId = 10, Status = "Completed", CompletedAt = Utc(10, 31, 18), UpdatedAt = Utc(11, 6), TotalAmount = 100 },
            new Booking { Id = 2, OwnerId = 10, Status = "Completed", UpdatedAt = Utc(11, 6), TotalAmount = 200 },
            new Booking { Id = 3, OwnerId = 20, Status = "Completed", CompletedAt = Utc(11, 1), TotalAmount = 900 },
            new Booking { Id = 4, OwnerId = 10, Status = "Returning" },
            new Booking { Id = 5, OwnerId = 10, Status = "Returned" },
            new Booking { Id = 6, OwnerId = 10, Status = "Confirmed" },
            new Booking { Id = 7, OwnerId = 10, Status = "Pending" },
            new Booking { Id = 8, OwnerId = 10, Status = "Cancelled" });
        db.BookingStatusHistory.Add(new() { BookingId = 2, ToStatus = "Completed", CreatedAt = Utc(10, 31, 16) });
        await db.SaveChangesAsync();
        var result = await new OwnerDashboardRepository(db, new Clock(Utc(10, 31, 18))).GetStatsAsync(10);
        Assert.Equal(300, result.TotalRevenue);
        Assert.Equal(7, result.TotalBookings);
        Assert.Equal(3, result.ActiveCount);
        Assert.Equal(1, result.OtherCount);
        Assert.Equal("2026-11", result.MonthlyRevenue.Last().Month);
        Assert.Equal(100, result.MonthlyRevenue.Last().Value);
        Assert.Equal(200, result.MonthlyRevenue.Single(x => x.Month == "2026-10").Value);
        Assert.DoesNotContain(result.RecentBookings, x => x.Id == 3);
    }

    [Theory]
    [InlineData(null)]
    [InlineData(10L)]
    public void CompletionMonthQueryTranslatesToPostgresWithoutConnecting(long? ownerId)
    {
        using var db = new AppDbContext(new DbContextOptionsBuilder<AppDbContext>()
            .UseNpgsql("Host=localhost;Database=translation_only;Username=test;Password=test").Options);
        var start = Utc(10, 1);
        var end = Utc(12, 1);
        var sql = db.CompletedForDashboard(ownerId).Where(b => b.CompletedAt >= start && b.CompletedAt < end)
            .GroupBy(b => new { b.CompletedAt!.Value.AddHours(7).Year, b.CompletedAt.Value.AddHours(7).Month })
            .Select(g => new { g.Key.Year, g.Key.Month, Revenue = g.Sum(b => b.PlatformFee) }).ToQueryString();
        Assert.Contains("GROUP BY", sql);
        Assert.Contains("MIN(", sql, StringComparison.OrdinalIgnoreCase);
    }
}
