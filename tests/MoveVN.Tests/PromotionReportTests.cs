using Microsoft.AspNetCore.Authorization;
using Microsoft.EntityFrameworkCore;
using MoveVN.Api.Controllers;
using MoveVN.Application.Common.Exceptions;
using MoveVN.Application.Modules.Promotions.DTOs;
using MoveVN.Domain.Entities;
using MoveVN.Infrastructure.Persistence;
using MoveVN.Infrastructure.Persistence.Repositories;

namespace MoveVN.Tests;

public class PromotionReportTests
{
    private static readonly DateTime Now = new(2026, 11, 27, 12, 0, 0, DateTimeKind.Utc);
    private sealed class Clock : TimeProvider { public override DateTimeOffset GetUtcNow() => new(Now); }
    private static AppDbContext CreateDb() => new(new DbContextOptionsBuilder<AppDbContext>()
        .UseInMemoryDatabase(Guid.NewGuid().ToString()).Options);
    private static Promotion Campaign(long id = 1) => new()
    {
        Id = id, Code = $"TEST{id}", Name = $"Campaign {id}", DiscountType = "Fixed", DiscountValue = 100,
        WhoBears = "Shared", OwnerBearsPercent = 60, IsActive = true, ApprovalStatus = "Approved",
        StartAt = Now.AddDays(-30), EndAt = Now.AddDays(10), MaxUsageCount = 100, CreatedAt = Now.AddDays(-30),
    };
    private static async Task Seed(AppDbContext db)
    {
        db.Promotions.Add(Campaign());
        db.Vehicles.Add(new Vehicle { Id = 1, OwnerId = 10, VehicleType = "Car" });
        db.Users.AddRange(new User { Id = 10, FullName = "Historical owner", Status = "Active" }, new User { Id = 20, FullName = "Customer", Status = "Active" });
        var statuses = new[] { "Completed", "Confirmed", "InProgress", "Cancelled", "Rejected", "Completed", "Cancelled" };
        for (var i = 0; i < statuses.Length; i++)
        {
            db.Bookings.Add(new Booking { Id = i + 1, BookingCode = $"MV{i + 1}", Status = statuses[i], VehicleId = 1, OwnerId = 10, CustomerId = 20 });
            db.PromotionUsages.Add(new PromotionUsage
            {
                Id = i + 1, PromotionId = 1, BookingId = i + 1, UserId = 20,
                CreatedAt = Now.AddDays(-1), DiscountAmount = 100, OwnerPaidAmount = 60, SystemPaidAmount = 40,
                WhoBears = "Shared", PromotionOwnerId = 10, IsReleased = i is 3 or 4 or 5,
                ReleaseReason = i is 3 or 4 or 5 ? "Test release" : null,
            });
        }
        await db.SaveChangesAsync();
    }

    [Fact]
    public async Task TotalsSeparateHeldCompletedReleasedAndAnomaliesWithoutInventingSpend()
    {
        await using var db = CreateDb(); await Seed(db);
        var result = await new PromotionReportReader(db, new Clock()).GetReportAsync(null, new(), default);
        Assert.Equal(7, result.Summary.Total);
        Assert.Equal(1, result.Summary.Completed);
        Assert.Equal(2, result.Summary.Held);
        Assert.Equal(3, result.Summary.Released);
        Assert.Equal(1, result.Summary.Other);
        Assert.Equal(100, result.Summary.Discount);
        Assert.Equal(40, result.Summary.SystemShare);
        Assert.Equal(60, result.Summary.OwnerShare);
        Assert.Equal(result.Summary.Discount, result.Campaigns.Sum(c => c.Metrics.Discount));
        Assert.Equal(result.Summary.Total, result.Trend.Sum(p => p.Metrics.Total));
        Assert.Equal(7, result.BookingStatuses.Sum(s => s.Count));
        Assert.All(db.ChangeTracker.Entries(), e => Assert.Equal(EntityState.Unchanged, e.State));
    }

    [Fact]
    public async Task VietnamDayBoundsAreInclusiveStartExclusiveNextDayAndUseApplicationDate()
    {
        await using var db = CreateDb(); await Seed(db);
        db.PromotionUsages.RemoveRange(db.PromotionUsages);
        var start = new DateTime(2026, 11, 25, 17, 0, 0, DateTimeKind.Utc);
        foreach (var (id, time) in new[] { (11, start.AddTicks(-1)), (12, start), (13, start.AddDays(1).AddTicks(-1)), (14, start.AddDays(1)) })
            db.PromotionUsages.Add(new() { Id = id, PromotionId = 1, BookingId = 1, UserId = 20, CreatedAt = time, DiscountAmount = 100 });
        await db.SaveChangesAsync();
        var result = await new PromotionReportReader(db, new Clock()).GetReportAsync(null, new() { From = new(2026, 11, 26), To = new(2026, 11, 26) }, default);
        Assert.Equal(2, result.Summary.Completed);
        Assert.Equal(200, result.Summary.Discount);
        Assert.Equal("2026-11-26", Assert.Single(result.Trend).Period);
    }

    [Fact]
    public async Task FiltersApplyToVehicleActuallyBookedAndFundingSnapshot()
    {
        await using var db = CreateDb(); await Seed(db);
        var reader = new PromotionReportReader(db, new Clock());
        Assert.Equal(7, (await reader.GetReportAsync(null, new() { VehicleType = "Car", Scope = "GlobalSharedCampaign", Funding = "Shared" }, default)).Summary.Total);
        Assert.Equal(0, (await reader.GetReportAsync(null, new() { VehicleType = "Motorbike" }, default)).Summary.Total);
        db.PromotionUsages.First().WhoBears = "Owner";
        await db.SaveChangesAsync();
        Assert.Equal(1, (await reader.GetReportAsync(null, new() { Funding = "Owner" }, default)).Summary.Total);
        await Assert.ThrowsAsync<ValidationException>(() => reader.GetReportAsync(null, new() { Funding = "Fake" }, default));
    }

    [Fact]
    public async Task ManagementCountsAreGlobalAndFilteringAndPagingStayOnServer()
    {
        await using var db = CreateDb();
        for (var i = 1; i <= 25; i++) db.Promotions.Add(Campaign(i));
        db.Promotions.Local.Single(p => p.Id == 25).ApprovalStatus = "PendingAdmin";
        db.Promotions.Local.Single(p => p.Id == 24).UsageCount = 90;
        await db.SaveChangesAsync();
        var reader = new PromotionReportReader(db, new Clock());
        var result = await reader.GetManagementAsync(new() { Status = "active", PageSize = 10, Page = 2 }, default);
        Assert.Equal(25, result.Summary.Total); Assert.Equal(24, result.Summary.Active);
        Assert.Equal(1, result.Summary.Pending); Assert.Equal(1, result.Summary.NearLimit);
        Assert.Equal(24, result.Programs.Total); Assert.Equal(10, result.Programs.Items.Count); Assert.Equal(2, result.Programs.Page);
        var pending = await reader.GetManagementAsync(new() { Status = "pending", Page = 99 }, default);
        Assert.Equal(25, Assert.Single(pending.Programs.Items).Id); Assert.Equal(1, pending.Programs.Page);
    }

    [Fact]
    public async Task UsageHistoryIsPagedJoinedAndPreservesReleasedAnnotations()
    {
        await using var db = CreateDb(); await Seed(db);
        var result = await new PromotionReportReader(db, new Clock()).GetUsagesAsync(1, 1, 2, "Released", default);
        Assert.Equal(3, result.Total); Assert.Equal(2, result.Items.Count);
        Assert.All(result.Items, u => { Assert.True(u.IsReleased); Assert.Equal(100, u.DiscountAmount); Assert.Equal("Customer", u.UserName); Assert.Equal("Historical owner", u.OwnerName); Assert.StartsWith("MV", u.BookingCode); });
    }

    [Fact]
    public async Task WithdrawnOwnersKeepHistoricalMetricsAndMissingResponsesArePending()
    {
        await using var db = CreateDb(); await Seed(db);
        db.Roles.Add(new Role { Id = 1, Name = "Owner" });
        db.Users.Add(new User { Id = 11, FullName = "Pending owner", Status = "Active" });
        db.UserRoles.AddRange(new UserRole { UserId = 10, RoleId = 1 }, new UserRole { UserId = 11, RoleId = 1 });
        db.OwnerPromotionParticipations.Add(new() { PromotionId = 1, OwnerId = 10, Status = "Withdrawn" });
        await db.SaveChangesAsync();
        var result = await new PromotionReportReader(db, new Clock()).GetOwnersAsync(1, 1, 20, default);
        var withdrawn = Assert.Single(result.Items, x => x.OwnerId == 10);
        Assert.Equal("Withdrawn", withdrawn.Status); Assert.Equal(100, withdrawn.Metrics.Discount);
        Assert.Equal("Pending", Assert.Single(result.Items, x => x.OwnerId == 11).Status);
    }

    [Fact]
    public async Task EmptyAndLongCampaignsAndInvalidIdsAreHandledExplicitly()
    {
        await using var db = CreateDb(); db.Promotions.Add(Campaign()); await db.SaveChangesAsync();
        var reader = new PromotionReportReader(db, new Clock());
        var empty = await reader.GetReportAsync(1, new(), default);
        Assert.Equal(0, empty.Summary.Total); Assert.Single(empty.Trend);
        var longReport = await reader.GetReportAsync(1, new() { From = new(2024, 1, 1) }, default);
        Assert.Equal("Month", longReport.Granularity);
        await Assert.ThrowsAsync<NotFoundException>(() => reader.GetReportAsync(999, new(), default));
        await Assert.ThrowsAsync<ValidationException>(() => reader.GetReportAsync(null, new() { From = new(2026, 11, 27), To = new(2026, 11, 26) }, default));
    }

    [Fact]
    public void ReportAggregateTranslatesToPostgresWithoutConnecting()
    {
        using var db = new AppDbContext(new DbContextOptionsBuilder<AppDbContext>()
            .UseNpgsql("Host=localhost;Database=translation_only;Username=test;Password=test").Options);
        var sql = PromotionReportReader.AggregateQuery(new PromotionReportReader(db).UsageRows(1)).ToQueryString();
        Assert.Contains("GROUP BY", sql); Assert.Contains("LEFT JOIN", sql); Assert.Contains("SUM(", sql, StringComparison.OrdinalIgnoreCase);
    }

    [Fact]
    public void ReportEndpointsRequireAdminRole()
        => Assert.Equal("Admin", Assert.Single(typeof(PromotionReportsController).GetCustomAttributes(typeof(AuthorizeAttribute), true).Cast<AuthorizeAttribute>()).Roles);
}
