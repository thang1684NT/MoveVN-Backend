using FluentAssertions;
using Microsoft.EntityFrameworkCore;
using MoveVN.Application.Modules.Admin.DTOs;
using MoveVN.Application.Modules.Admin.Interfaces;
using MoveVN.Application.Modules.Reporting.DTOs;
using MoveVN.Domain.Entities;
using MoveVN.Infrastructure.Persistence;
using MoveVN.Infrastructure.Services;

namespace MoveVN.Tests;

public class AdminUserStatisticsTests
{
    private static readonly ReportPeriod Period = new(new(2026, 10, 1), new(2026, 10, 2), "day");

    private sealed class ActivityReader(UserDailyActivitySnapshot snapshot) : IUserDailyActivityReader
    {
        public Task<UserDailyActivitySnapshot> ReadAsync(DateOnly from, DateOnly to, CancellationToken ct = default)
            => Task.FromResult(snapshot);
    }

    private static AppDbContext Context() => new(new DbContextOptionsBuilder<AppDbContext>()
        .UseInMemoryDatabase(Guid.NewGuid().ToString()).Options);

    private static async Task Seed(AppDbContext db)
    {
        db.Roles.AddRange(new Role { Id = 1, Name = "Customer" }, new Role { Id = 2, Name = "Owner" },
            new Role { Id = 3, Name = "Admin" });
        db.Users.AddRange(
            new User { Id = 1, Email = "one@test.local", CreatedAt = Period.StartUtc, IsOnline = true },
            new User { Id = 2, Email = "two@test.local", CreatedAt = Period.StartUtc.AddTicks(-1) },
            new User { Id = 3, Email = "admin@test.local", CreatedAt = Period.StartUtc, IsOnline = true },
            new User { Id = 4, Email = "later@test.local", CreatedAt = Period.EndUtc });
        db.UserRoles.AddRange(
            new UserRole { Id = 1, UserId = 1, RoleId = 1 },
            new UserRole { Id = 2, UserId = 2, RoleId = 1 },
            new UserRole { Id = 3, UserId = 2, RoleId = 2 },
            new UserRole { Id = 4, UserId = 3, RoleId = 3 },
            new UserRole { Id = 5, UserId = 4, RoleId = 1 });
        await db.SaveChangesAsync();
        db.ChangeTracker.Clear();
    }

    private static UserDailyActivitySnapshot Snapshot(DateOnly coverage) => new(true, coverage,
    [
        new(1, new(2026, 10, 1)), new(1, new(2026, 10, 1)),
        new(1, new(2026, 10, 2)), new(2, new(2026, 10, 2)),
        new(3, new(2026, 10, 1)), new(4, new(2026, 10, 3))
    ]);

    [Fact]
    public async Task ExcludesAdminsUsesVietnamCreationDaysAndDeduplicatesActiveUsers()
    {
        await using var db = Context();
        await Seed(db);
        var service = new AdminUserStatisticsService(db, new ActivityReader(Snapshot(Period.FromDate)));

        var all = await service.GetAsync(Period, null);
        all.TotalUsers.Should().Be(3);
        all.NewUsers.Should().Be(1);
        all.OnlineUsers.Should().Be(1);
        all.ActiveUsers.Should().Be(2);
        all.Trend.Select(point => point.NewUsers).Should().Equal(1, 0);
        all.Trend.Select(point => point.ActiveUsers).Should().Equal(1, 2);

        var owners = await service.GetAsync(Period, "Owner");
        owners.TotalUsers.Should().Be(1);
        owners.NewUsers.Should().Be(0);
        owners.ActiveUsers.Should().Be(1);
        owners.Trend.Select(point => point.ActiveUsers).Should().Equal(0, 1);

        var monthly = await service.GetAsync(Period with { Granularity = "month" }, null);
        monthly.Trend.Should().ContainSingle();
        monthly.Trend[0].ActiveUsers.Should().Be(2);
    }

    [Fact]
    public async Task HistoricalBucketsBeforeCoverageAreUnknownRatherThanZero()
    {
        await using var db = Context();
        await Seed(db);
        var service = new AdminUserStatisticsService(db, new ActivityReader(Snapshot(new(2026, 10, 2))));

        var result = await service.GetAsync(Period, "Customer");
        result.ActiveUsers.Should().BeNull();
        result.Trend[0].ActiveUsers.Should().BeNull();
        result.Trend[1].ActiveUsers.Should().Be(2);
        result.NewUsers.Should().Be(1);
    }

    [Fact]
    public void RejectsUnsupportedRoleAndFuturePeriod()
    {
        var now = new DateTime(2026, 10, 2, 12, 0, 0, DateTimeKind.Utc);
        new AdminUserStatisticsRequest { Role = "Unknown" }.Invoking(request => request.Validate(now))
            .Should().Throw<ArgumentException>();
        new AdminUserStatisticsRequest { FromDate = new(2026, 10, 1), ToDate = new(2026, 10, 3) }
            .Invoking(request => request.Validate(now)).Should().Throw<ArgumentException>();
    }
}
