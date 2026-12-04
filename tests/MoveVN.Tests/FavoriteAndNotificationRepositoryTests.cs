using Microsoft.EntityFrameworkCore;
using Microsoft.Data.Sqlite;
using MoveVN.Application.Common.Exceptions;
using MoveVN.Application.Modules.Auth.Interfaces;
using MoveVN.Application.Modules.Owner.Services;
using MoveVN.Application.Modules.Vehicles.Services;
using MoveVN.Domain.Entities;
using MoveVN.Infrastructure.Persistence;
using MoveVN.Infrastructure.Persistence.Repositories;

namespace MoveVN.Tests;

public class FavoriteAndNotificationRepositoryTests
{
    private static AppDbContext CreateDb() => new(new DbContextOptionsBuilder<AppDbContext>()
        .UseInMemoryDatabase(Guid.NewGuid().ToString()).Options);

    private sealed class Actor(long? id) : ICurrentUserContext { public long? UserId => id; }

    [Fact]
    public async Task FavoritesPageBeyondFiftyIsStableScopedAndExcludesUnavailableVehicles()
    {
        await using var db = CreateDb();
        var time = new DateTime(2026, 11, 7, 0, 0, 0, DateTimeKind.Utc);
        db.Set<VehicleBrand>().Add(new() { Id = 1, Name = "Brand" });
        db.Set<VehicleModel>().Add(new() { Id = 1, BrandId = 1, Name = "Model" });
        db.Users.Add(new User { Id = 42, Status = "Active" });
        for (var id = 1; id <= 53; id++)
        {
            db.Vehicles.Add(new Vehicle { Id = id, OwnerId = 42, BrandId = 1, ModelId = 1, Status = "Approved",
                ModerationHoldReportId = id == 53 ? Guid.NewGuid() : null });
            db.FavoriteVehicles.Add(new() { CustomerId = id == 52 ? 20 : 10, VehicleId = id, CreatedAt = time });
        }
        db.VehiclePricing.Add(new() { VehicleId = 1, PricingMode = "Fixed", FixedPricePerDay = 120000, CurrentPricePerDay = 120000 });
        await db.SaveChangesAsync();
        var service = new FavoriteVehicleService(new FavoriteVehicleRepository(db), new Actor(10));
        var first = await service.GetPagedAsync(1, 50, default);
        var last = await service.GetPagedAsync(2, 50, default);
        Assert.Equal(51, first.TotalCount);
        Assert.Equal(50, first.Items.Count);
        Assert.Equal(51, first.Items[0].Id); // Same timestamp: order by vehicle ID as tie-breaker.
        var item = Assert.Single(last.Items);
        Assert.Equal(1, item.Id);
        Assert.Equal(120000m, item.FixedPricePerDay);
        Assert.Equal(120000m, item.CurrentPricePerDay);
        Assert.DoesNotContain(first.Items, x => x.Id == 52 || x.Id == 53);
        Assert.Empty((await service.GetPagedAsync(3, 50, default)).Items);
        Assert.Equal(1, (await service.GetPagedAsync(0, 0, default)).PageSize);
    }

    [Fact]
    public async Task FavoriteAndOwnerServicesRequireAuthenticatedUser()
    {
        await using var db = CreateDb();
        var favorites = new FavoriteVehicleService(new FavoriteVehicleRepository(db), new Actor(null));
        var owner = new OwnerDashboardService(new OwnerDashboardRepository(db), new Actor(null));
        await Assert.ThrowsAsync<AppException>(() => favorites.GetIdsAsync(default));
        await Assert.ThrowsAsync<AppException>(() => favorites.GetPagedAsync(1, 12, default));
        await Assert.ThrowsAsync<AppException>(() => favorites.AddAsync(1, default));
        await Assert.ThrowsAsync<AppException>(() => favorites.RemoveAsync(1, default));
        await Assert.ThrowsAsync<AppException>(() => owner.GetStatsAsync());
    }

    [Fact]
    public async Task NotificationPagingAndMarkAllReadRespectRecipientAndInAppChannel()
    {
        await using var db = CreateDb();
        var now = DateTime.UtcNow;
        db.Notifications.AddRange(
            new Notification { Id = 1, UserId = 10, Channel = "InApp", CreatedAt = now },
            new Notification { Id = 2, UserId = 10, Channel = "Both", CreatedAt = now },
            new Notification { Id = 3, UserId = 10, Channel = "Email", CreatedAt = now },
            new Notification { Id = 4, UserId = 20, Channel = "InApp", CreatedAt = now },
            new Notification { Id = 5, UserId = 10, Channel = "InApp", IsRead = true, CreatedAt = now });
        await db.SaveChangesAsync();
        var repo = new NotificationRepository(db);
        Assert.Equal(2, await repo.GetUnreadCountAsync(10, default));
        var page = await repo.GetMineAsync(10, true, 2, 1, default);
        Assert.Equal(2, page.TotalCount);
        Assert.Equal(1, Assert.Single(page.Items).Id);
        Assert.Equal(2, await repo.MarkAllReadAsync(10, now, default));
        Assert.Equal(0, await repo.MarkAllReadAsync(10, now, default));
        Assert.Equal(0, await repo.GetUnreadCountAsync(10, default));
        Assert.False((await db.Notifications.FindAsync(3L))!.IsRead);
        Assert.False((await db.Notifications.FindAsync(4L))!.IsRead);
        Assert.Equal(3, (await repo.GetMineAsync(10, false, 1, 10, default)).TotalCount);
    }

    [Fact]
    public async Task DuplicateNotificationReturnsPersistedRecordAndLeavesContextUsable()
    {
        await using var connection = new SqliteConnection("Data Source=:memory:");
        await connection.OpenAsync();
        await using var db = new AppDbContext(new DbContextOptionsBuilder<AppDbContext>().UseSqlite(connection).Options);
        await db.Database.EnsureCreatedAsync();
        db.Users.Add(new() { Id = 10, Email = "test@example.invalid", FullName = "Test" });
        await db.SaveChangesAsync();
        var repo = new NotificationRepository(db);
        var first = await repo.AddOrGetAsync(new() { UserId = 10, Title = "First", Channel = "InApp", DeduplicationKey = "same-event" }, default);
        var duplicate = await repo.AddOrGetAsync(new() { UserId = 10, Title = "Retry", Channel = "InApp", DeduplicationKey = "same-event" }, default);
        Assert.Equal(first.Id, duplicate.Id);
        Assert.Equal("First", duplicate.Title);
        Assert.Equal(1, await db.Notifications.CountAsync());
        await repo.AddOrGetAsync(new() { UserId = 10, Title = "Next", Channel = "InApp", DeduplicationKey = "next-event" }, default);
        Assert.Equal(2, await db.Notifications.CountAsync());
    }
}
