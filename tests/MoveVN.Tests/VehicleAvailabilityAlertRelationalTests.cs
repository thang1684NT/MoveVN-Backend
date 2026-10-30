using Microsoft.Data.Sqlite;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Logging.Abstractions;
using MoveVN.Domain.Entities;
using MoveVN.Infrastructure.Persistence;
using MoveVN.Application.Modules.AvailabilityAlerts.Services;
using MoveVN.Infrastructure.Persistence.Repositories;

namespace MoveVN.Tests;

// Real relational updates and constraints in an ephemeral SQLite database. PostgreSQL-specific
// locks, concurrent workers and rollbacks remain covered separately by the opt-in PG suite.
public class VehicleAvailabilityAlertRelationalTests
{
    [Fact]
    public async Task Cancel_updates_only_the_owned_active_record_and_is_idempotent()
    {
        await using var f = await Fixture.CreateAsync();
        var own = f.Alert(1); var other = f.Alert(3); f.Db.VehicleAvailabilityAlerts.AddRange(own, other); await f.Db.SaveChangesAsync();
        Assert.False(await f.Service.CancelAsync(3, own.Id, default));
        Assert.True(await f.Service.CancelAsync(1, own.Id, default)); f.Db.ChangeTracker.Clear();
        var closedAt = (await f.Db.VehicleAvailabilityAlerts.SingleAsync(x => x.Id == own.Id)).ClosedAt;
        Assert.NotNull(closedAt); Assert.True(await f.Service.CancelAsync(1, own.Id, default)); f.Db.ChangeTracker.Clear();
        var closed = await f.Db.VehicleAvailabilityAlerts.SingleAsync(x => x.Id == own.Id);
        Assert.Equal(AvailabilityAlertStatus.Cancelled, closed.Status); Assert.Equal(closedAt, closed.ClosedAt);
        Assert.Equal(AvailabilityAlertStatus.Active, (await f.Db.VehicleAvailabilityAlerts.SingleAsync(x => x.Id == other.Id)).Status);
        Assert.False(await f.Service.CancelAsync(1, 9999, default)); Assert.Empty(await f.Db.Notifications.ToListAsync());
    }

    [Theory]
    [InlineData(AvailabilityAlertStatus.Notified)]
    [InlineData(AvailabilityAlertStatus.Cancelled)]
    [InlineData(AvailabilityAlertStatus.Expired)]
    [InlineData(AvailabilityAlertStatus.Booked)]
    public async Task Cancel_preserves_terminal_state_and_original_closed_time(string status)
    {
        await using var f = await Fixture.CreateAsync(); var item = f.Alert(1); item.Status = status; item.ClosedAt = f.Start.AddDays(-2);
        f.Db.VehicleAvailabilityAlerts.Add(item); await f.Db.SaveChangesAsync();
        Assert.True(await f.Service.CancelAsync(1, item.Id, default)); f.Db.ChangeTracker.Clear();
        var stored = await f.Db.VehicleAvailabilityAlerts.SingleAsync();
        Assert.Equal(status, stored.Status); Assert.Equal(item.ClosedAt, stored.ClosedAt);
    }

    [Fact]
    public async Task Unique_index_rejects_duplicate_active_period_but_allows_other_users_and_reregistration()
    {
        await using var f = await Fixture.CreateAsync(); var first = f.Alert(1);
        f.Db.VehicleAvailabilityAlerts.AddRange(first, f.Alert(3)); await f.Db.SaveChangesAsync();
        var duplicate = f.Alert(1); f.Db.VehicleAvailabilityAlerts.Add(duplicate);
        await Assert.ThrowsAsync<DbUpdateException>(() => f.Db.SaveChangesAsync()); f.Db.Entry(duplicate).State = EntityState.Detached;
        Assert.Equal(2, await f.Db.VehicleAvailabilityAlerts.CountAsync());
        Assert.True(await f.Service.CancelAsync(1, first.Id, default)); f.Db.ChangeTracker.Clear();
        f.Db.VehicleAvailabilityAlerts.Add(f.Alert(1)); await f.Db.SaveChangesAsync();
        Assert.Equal(3, await f.Db.VehicleAvailabilityAlerts.CountAsync());
        Assert.Equal(1, await f.Db.VehicleAvailabilityAlerts.CountAsync(x => x.UserId == 1 && x.Status == AvailabilityAlertStatus.Active));
    }

    [Theory]
    [InlineData(0)]
    [InlineData(-1)]
    public async Task Database_rejects_nonpositive_periods(int endOffsetHours)
    {
        await using var f = await Fixture.CreateAsync(); var item = f.Alert(1); item.EndDate = item.StartDate.AddHours(endOffsetHours);
        f.Db.VehicleAvailabilityAlerts.Add(item); await Assert.ThrowsAsync<DbUpdateException>(() => f.Db.SaveChangesAsync());
        f.Db.ChangeTracker.Clear(); Assert.Empty(await f.Db.VehicleAvailabilityAlerts.ToListAsync());
    }

    [Fact]
    public async Task Database_rejects_unknown_lifecycle_states()
    {
        await using var f = await Fixture.CreateAsync(); var item = f.Alert(1); item.Status = "UnexpectedState";
        f.Db.VehicleAvailabilityAlerts.Add(item); await Assert.ThrowsAsync<DbUpdateException>(() => f.Db.SaveChangesAsync());
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public async Task Foreign_keys_reject_unknown_users_and_vehicles(bool unknownUser)
    {
        await using var f = await Fixture.CreateAsync(); var item = f.Alert(unknownUser ? 999 : 1);
        if (!unknownUser) item.VehicleId = 999;
        f.Db.VehicleAvailabilityAlerts.Add(item); await Assert.ThrowsAsync<DbUpdateException>(() => f.Db.SaveChangesAsync());
    }

    [Fact]
    public async Task Deleting_a_vehicle_removes_its_subscriptions_without_orphans()
    {
        await using var f = await Fixture.CreateAsync(); f.Db.VehicleAvailabilityAlerts.AddRange(f.Alert(1), f.Alert(3)); await f.Db.SaveChangesAsync();
        f.Db.ChangeTracker.Clear(); f.Db.Vehicles.Remove(await f.Db.Vehicles.SingleAsync()); await f.Db.SaveChangesAsync();
        Assert.Empty(await f.Db.VehicleAvailabilityAlerts.ToListAsync()); Assert.Equal(3, await f.Db.Users.CountAsync());
    }

    private sealed class Fixture(SqliteConnection connection, AppDbContext db) : IAsyncDisposable
    {
        public AppDbContext Db => db;
        public DateTime Start { get; } = DateTime.UtcNow.Date.AddDays(20).AddHours(3);
        public VehicleAvailabilityAlertService Service => new(new VehicleAvailabilityAlertRepository(db), new UnitOfWork(db), new VehicleAvailabilityAlertTests.Realtime(), NullLogger<VehicleAvailabilityAlertService>.Instance);
        public VehicleAvailabilityAlert Alert(long userId) => new() { UserId = userId, VehicleId = 10, StartDate = Start, EndDate = Start.AddDays(1) };
        public static async Task<Fixture> CreateAsync()
        {
            var connection = new SqliteConnection("Data Source=:memory:;Foreign Keys=True"); await connection.OpenAsync();
            var db = new AppDbContext(new DbContextOptionsBuilder<AppDbContext>().UseSqlite(connection).Options);
            var f = new Fixture(connection, db);
            try
            {
                await db.Database.EnsureCreatedAsync();
                db.Users.AddRange(new User { Id = 1, Email = "renter@example.test", Status = "Active" }, new User { Id = 2, Email = "owner@example.test", Status = "Active" }, new User { Id = 3, Email = "other@example.test", Status = "Active" });
                db.VehicleBrand.Add(new() { Id = 1, Name = "Honda", VehicleType = "Car" }); db.VehicleModel.Add(new() { Id = 1, BrandId = 1, Name = "City" });
                db.Vehicles.Add(new() { Id = 10, OwnerId = 2, BrandId = 1, ModelId = 1, Status = VehicleStatus.Approved });
                await db.SaveChangesAsync(); return f;
            }
            catch { await f.DisposeAsync(); throw; }
        }
        public async ValueTask DisposeAsync() { await db.DisposeAsync(); await connection.DisposeAsync(); }
    }
}
