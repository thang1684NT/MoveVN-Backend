using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Diagnostics;
using MoveVN.Application.Modules.Admin.Services;
using MoveVN.Application.Common;
using MoveVN.Application.Interfaces;
using MoveVN.Application.Modules.AdminDashboard;
using MoveVN.Domain.Entities;
using MoveVN.Infrastructure.Persistence;
using MoveVN.Infrastructure.Persistence.Repositories;
using System.Data;
using System.Data.Common;

namespace MoveVN.Tests;

public sealed class OperationsWorkspaceTests
{
    private static readonly DateTime Now = new(2026, 11, 20, 2, 0, 0, DateTimeKind.Utc);
    private static readonly DateTime LocalMidnight = new(2026, 11, 19, 17, 0, 0, DateTimeKind.Utc);

    private sealed class FrozenClock : TimeProvider
    {
        public override DateTimeOffset GetUtcNow() => new(Now);
    }

    private static AppDbContext Database() => new(new DbContextOptionsBuilder<AppDbContext>()
        .UseInMemoryDatabase(Guid.NewGuid().ToString()).Options);

    [Fact]
    public async Task QueuesRespectSlaAssignmentEscalationAndVietnamBookingDay()
    {
        await using var db = Database();
        db.SupportTickets.AddRange(
            new SupportTicket { Id = 1, TicketNumber = "URGENT-OVERDUE", UserId = 101, AssignedStaffId = 7, Status = "Open", Priority = "Urgent", CreatedAt = LocalMidnight.AddHours(-1) },
            new SupportTicket { Id = 2, TicketNumber = "OTHER-ASSIGNEE", UserId = 101, AssignedStaffId = 8, Status = "InProgress", Priority = "High", CreatedAt = LocalMidnight.AddHours(-2) },
            new SupportTicket { Id = 3, TicketNumber = "UNASSIGNED", UserId = 101, Status = "Open", Priority = "Normal", CreatedAt = LocalMidnight });
        db.SupportSlaCycles.AddRange(
            new SupportSlaCycle { TicketId = 1, Number = 1, Priority = "Urgent", StartedAt = LocalMidnight, ResponseDueAt = Now.AddMinutes(-30), ResolutionDueAt = Now.AddMinutes(30), WarningMinutes = 10 },
            new SupportSlaCycle { TicketId = 2, Number = 1, Priority = "High", StartedAt = LocalMidnight, ResponseDueAt = Now.AddMinutes(60), ResolutionDueAt = Now.AddHours(2), WarningMinutes = 10 });
        db.Disputes.AddRange(
            new Dispute { Id = 1, AssignedStaffId = 7, Status = "Investigating", CreatedAt = LocalMidnight, UpdatedAt = LocalMidnight },
            new Dispute { Id = 2, Status = "Investigating", AdminManaged = true, CreatedAt = LocalMidnight, UpdatedAt = LocalMidnight },
            new Dispute { Id = 3, Status = "Escalated", EscalatedAt = LocalMidnight, CreatedAt = LocalMidnight, UpdatedAt = LocalMidnight });
        db.Bookings.AddRange(
            new Booking { Id = 1, BookingCode = "TODAY", Status = "Pending", CreatedAt = LocalMidnight },
            new Booking { Id = 2, BookingCode = "YESTERDAY", Status = "Pending", CreatedAt = LocalMidnight.AddTicks(-1) });
        db.BookingStatusHistory.Add(new BookingStatusHistory { Id = 1, BookingId = 1, ToStatus = "Pending", CreatedAt = LocalMidnight });
        await db.SaveChangesAsync();

        var repository = new OperationsWorkspaceRepository(db, new FrozenClock());
        var all = await repository.GetAsync(7, false, "all", default);
        Assert.Equal(1, all.OverdueTickets);
        Assert.Equal(7, all.OverdueTrend.Count);
        Assert.Equal(9, all.Queues.Count);
        Assert.All(all.Queues, queue => Assert.Equal(7, queue.Trend.Count));
        Assert.Equal(1, all.TodayBookings);
        Assert.Equal(new[] { "URGENT-OVERDUE", "OTHER-ASSIGNEE", "UNASSIGNED" }, all.Queues.Single(x => x.Kind == "support").Items.Select(x => x.Reference));
        Assert.Equal(new long[] { 1 }, all.Queues.Single(x => x.Kind == "disputes").Items.Select(x => x.Id));
        Assert.Null(all.RevenueTrend);
        Assert.Contains(all.Activity, x => x.Kind == "bookings" && x.Reference == "TODAY");
        Assert.DoesNotContain(all.Activity, x => x.Kind == "bookings" && x.Reference == "YESTERDAY");

        var mine = await repository.GetAsync(7, false, "mine", default);
        Assert.Single(mine.Queues.Single(x => x.Kind == "support").Items);
        Assert.Single(mine.Queues.Single(x => x.Kind == "disputes").Items);
        Assert.Equal(1, mine.OverdueTickets);

        var unassigned = await repository.GetAsync(7, true, "unassigned", default);
        Assert.Equal(new[] { "UNASSIGNED" }, unassigned.Queues.Single(x => x.Kind == "support").Items.Select(x => x.Reference));
        Assert.Equal(new long[] { 3, 2 }, unassigned.Queues.Single(x => x.Kind == "disputes").Items.Select(x => x.Id));
        Assert.NotNull(unassigned.RevenueTrend);

        var staffUnassigned = await repository.GetAsync(7, false, "unassigned", default);
        Assert.Empty(staffUnassigned.Queues.Single(x => x.Kind == "disputes").Items);
    }

    [Fact]
    public async Task EveryWorkspaceQueryCompilesForPostgresWithoutConnecting()
    {
        var commands = new EmptyPostgresResults();
        await using var db = new AppDbContext(new DbContextOptionsBuilder<AppDbContext>()
            .UseNpgsql("Host=127.0.0.1;Port=1;Database=offline_translation;Username=test;Password=test;Timeout=1")
            .AddInterceptors(new NoConnection(), commands).Options);
        var result = await new OperationsWorkspaceRepository(db, new FrozenClock()).GetAsync(7, true, "all", default);
        Assert.Equal(9, result.Queues.Count);
        Assert.All(result.Queues, queue => Assert.Empty(queue.Items));
        Assert.Contains(commands.Sql, sql => sql.Contains("LEFT JOIN", StringComparison.Ordinal));
        Assert.Contains(commands.Sql, sql => sql.Contains("GROUP BY", StringComparison.Ordinal));
    }

    [Fact]
    public async Task PostStatsSeparateInventoryCountsFromRecentAddsAndFilterTheRecentList()
    {
        await using var db = Database();
        var today = VietnamTime.Date(DateTime.UtcNow);
        var brand = new VehicleBrand { Id = 1, Name = "Toyota", VehicleType = "Car" };
        var carModel = new VehicleModel { Id = 1, BrandId = 1, Name = "Vios" };
        var scooterModel = new VehicleModel { Id = 2, BrandId = 1, Name = "Vision" };
        db.VehicleBrand.Add(brand);
        db.VehicleModel.AddRange(carModel, scooterModel);
        db.Vehicles.AddRange(
            new Vehicle { Id = 1, OwnerId = 10, BrandId = 1, ModelId = 1, Brand = brand, Model = carModel, VehicleType = "Car", Status = "Pending", LicensePlate = "43A-001", CreatedAt = DateTime.UtcNow.AddDays(-1) },
            new Vehicle { Id = 2, OwnerId = 10, BrandId = 1, ModelId = 1, Brand = brand, Model = carModel, VehicleType = "Car", Status = "Approved", LicensePlate = "43A-002", CreatedAt = VietnamTime.StartOfDayUtc(today.AddDays(-10)) },
            new Vehicle { Id = 3, OwnerId = 20, BrandId = 1, ModelId = 2, Brand = brand, Model = scooterModel, VehicleType = "Motorbike", Status = "Approved", LicensePlate = "43A-003", CreatedAt = DateTime.UtcNow.AddDays(-2) },
            new Vehicle { Id = 4, OwnerId = 30, BrandId = 1, ModelId = 1, Brand = brand, Model = carModel, VehicleType = "Car", Status = "Hidden", LicensePlate = "43A-004", CreatedAt = DateTime.UtcNow.AddDays(-2) });
        await db.SaveChangesAsync();

        var service = new AdminPostManagementService(new VehicleCatalogRepository(db), null!, null!, null!, null!);
        var result = await service.GetPostStatsAsync(default, 7, "Motorbike");

        Assert.Equal(4, result.TotalVehicles);
        Assert.Equal(3, result.AddedInPeriod);
        Assert.Equal(3, result.TotalOwners);
        Assert.Equal(1, result.HiddenListings);
        Assert.Equal(1, result.PendingListings);
        Assert.Equal(2, result.ApprovedListings);
        Assert.Equal(2, result.VehicleTypes.Single(x => x.VehicleType == "Car").AddedInPeriod);
        Assert.Equal(new long[] { 3 }, result.RecentPosts.Select(x => x.Id));
        Assert.All(result.MonthlyPostStats, x => Assert.True(x.Count >= 0));
        await Assert.ThrowsAsync<MoveVN.Application.Common.Exceptions.AppException>(() => service.GetPostStatsAsync(default, 8));
    }

    // Compile and execute the complete LINQ pipeline using Npgsql's translator. The connection is
    // suppressed and empty readers substitute query results; this never contacts a database.
    private sealed class NoConnection : DbConnectionInterceptor
    {
        public override ValueTask<InterceptionResult> ConnectionOpeningAsync(DbConnection connection, ConnectionEventData eventData,
            InterceptionResult result, CancellationToken cancellationToken = default)
            => ValueTask.FromResult(InterceptionResult.Suppress());
    }

    private sealed class EmptyPostgresResults : DbCommandInterceptor
    {
        public List<string> Sql { get; } = [];
        public override ValueTask<InterceptionResult<DbDataReader>> ReaderExecutingAsync(DbCommand command, CommandEventData eventData,
            InterceptionResult<DbDataReader> result, CancellationToken cancellationToken = default)
        {
            Sql.Add(command.CommandText);
            var table = new DataTable();
            table.Columns.Add("value", typeof(int));
            if (command.CommandText.StartsWith("SELECT count(*)", StringComparison.OrdinalIgnoreCase)
                && !command.CommandText.Contains("GROUP BY", StringComparison.Ordinal)) table.Rows.Add(0);
            return ValueTask.FromResult(InterceptionResult<DbDataReader>.SuppressWithResult(table.CreateDataReader()));
        }
    }
}
