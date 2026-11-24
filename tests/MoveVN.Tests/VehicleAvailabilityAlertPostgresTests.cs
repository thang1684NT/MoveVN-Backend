using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Logging.Abstractions;
using MoveVN.Application.Common.Exceptions;
using MoveVN.Domain.Entities;
using MoveVN.Infrastructure.Persistence;
using MoveVN.Application.Modules.AvailabilityAlerts.Services;
using MoveVN.Infrastructure.Persistence.Repositories;
using Npgsql;

namespace MoveVN.Tests;

// Opt-in only: never read the application connection string or touch its database.
public sealed class AvailabilityAlertPgFact : FactAttribute
{
    public AvailabilityAlertPgFact()
    {
        if (string.IsNullOrWhiteSpace(Environment.GetEnvironmentVariable("AVAILABILITY_ALERT_TEST_PG")))
            Skip = "Set AVAILABILITY_ALERT_TEST_PG to an isolated local movevn_availability_test_* database.";
    }
}

public class VehicleAvailabilityAlertPostgresTests
{
    [AvailabilityAlertPgFact]
    public async Task Concurrent_registration_and_workers_create_one_subscription_and_one_notification()
    {
        await using var f = await Fixture.CreateAsync();
        await using var a = f.Context(); await using var b = f.Context();
        var registrations = await Task.WhenAll(f.Service(a).RegisterAsync(1, 10, f.Start, f.End, default),
            f.Service(b).RegisterAsync(1, 10, f.Start, f.End, default));
        Assert.Equal(registrations[0].Id, registrations[1].Id);
        await using (var db = f.Context())
        {
            Assert.Equal(1, await db.VehicleAvailabilityAlerts.CountAsync());
            await db.Bookings.ExecuteUpdateAsync(s => s.SetProperty(x => x.Status, "Cancelled"));
        }
        a.ChangeTracker.Clear(); b.ChangeTracker.Clear();
        await Task.WhenAll(f.Service(a).ScanAsync(default), f.Service(b).ScanAsync(default));
        await using var check = f.Context();
        Assert.Equal(AvailabilityAlertStatus.Notified, (await check.VehicleAvailabilityAlerts.SingleAsync()).Status);
        Assert.Equal(1, await check.Notifications.CountAsync());
    }

    [AvailabilityAlertPgFact]
    public async Task Parallel_registrations_cannot_exceed_the_active_user_limit()
    {
        await using var f = await Fixture.CreateAsync();
        await using (var db = f.Context())
        {
            for (var i = 0; i < 49; i++) db.VehicleAvailabilityAlerts.Add(new() { UserId = 1, VehicleId = 10,
                StartDate = f.Start.AddMinutes(i), EndDate = f.End.AddMinutes(i) });
            await db.SaveChangesAsync();
        }
        await using var a = f.Context(); await using var b = f.Context();
        async Task<bool> Register(AppDbContext db, int hours)
        {
            try { await f.Service(db).RegisterAsync(1, 10, f.Start.AddHours(hours), f.End.AddHours(hours), default); return true; }
            catch (AppException) { return false; }
        }
        Assert.Single((await Task.WhenAll(Register(a, 2), Register(b, 3))).Where(x => x));
        await using var check = f.Context(); Assert.Equal(50, await check.VehicleAvailabilityAlerts.CountAsync());
    }

    [AvailabilityAlertPgFact]
    public async Task Cancellation_is_owned_and_idempotent_and_never_notifies()
    {
        await using var f = await Fixture.CreateAsync(); await using var db = f.Context(); var service = f.Service(db);
        var alert = await service.RegisterAsync(1, 10, f.Start, f.End, default);
        Assert.False(await service.CancelAsync(3, alert.Id, default));
        Assert.True(await service.CancelAsync(1, alert.Id, default)); Assert.True(await service.CancelAsync(1, alert.Id, default));
        await db.Bookings.ExecuteUpdateAsync(s => s.SetProperty(x => x.Status, "Cancelled")); db.ChangeTracker.Clear();
        await service.ScanAsync(default);
        Assert.Equal(AvailabilityAlertStatus.Cancelled, (await db.VehicleAvailabilityAlerts.AsNoTracking().SingleAsync()).Status);
        Assert.Empty(await db.Notifications.ToListAsync());
    }

    [AvailabilityAlertPgFact]
    public async Task Failed_notification_insert_rolls_back_subscription_state_for_retry()
    {
        await using var f = await Fixture.CreateAsync(); long id;
        await using (var db = f.Context())
        {
            id = (await f.Service(db).RegisterAsync(1, 10, f.Start, f.End, default)).Id;
            // Force the unique notification constraint to fail inside the scanner transaction.
            db.Notifications.Add(new() { UserId = 1, Channel = "InApp", DeduplicationKey = $"vehicle-availability:{id}" });
            await db.SaveChangesAsync(); await db.Bookings.ExecuteUpdateAsync(s => s.SetProperty(x => x.Status, "Cancelled"));
        }
        await using (var db = f.Context()) await Assert.ThrowsAsync<DbUpdateException>(() => f.Service(db).ScanAsync(default));
        await using var check = f.Context();
        Assert.Equal(AvailabilityAlertStatus.Active, (await check.VehicleAvailabilityAlerts.SingleAsync()).Status);
        await check.Notifications.ExecuteDeleteAsync(); check.ChangeTracker.Clear();
        await f.Service(check).ScanAsync(default);
        Assert.Equal(1, await check.Notifications.CountAsync());
    }

    [AvailabilityAlertPgFact]
    public async Task Realtime_failure_keeps_durable_inbox_and_does_not_duplicate_on_retry()
    {
        await using var f = await Fixture.CreateAsync(); await using var db = f.Context();
        var service = new VehicleAvailabilityAlertService(new VehicleAvailabilityAlertRepository(db), new UnitOfWork(db), new VehicleAvailabilityAlertTests.Realtime { Fail = true }, NullLogger<VehicleAvailabilityAlertService>.Instance);
        await service.RegisterAsync(1, 10, f.Start, f.End, default);
        await db.Bookings.ExecuteUpdateAsync(s => s.SetProperty(x => x.Status, "Cancelled")); db.ChangeTracker.Clear();
        await service.ScanAsync(default); await service.ScanAsync(default);
        Assert.Equal(1, await db.Notifications.CountAsync());
        Assert.Equal(AvailabilityAlertStatus.Notified, (await db.VehicleAvailabilityAlerts.SingleAsync()).Status);
    }

    private sealed class Fixture : IAsyncDisposable
    {
        private readonly string connectionString;
        private readonly string schema = "availability_" + Guid.NewGuid().ToString("N");
        public DateTime Start { get; } = DateTime.UtcNow.Date.AddDays(10).AddHours(3);
        public DateTime End => Start.AddDays(1);
        private Fixture()
        {
            var cs = new NpgsqlConnectionStringBuilder(Environment.GetEnvironmentVariable("AVAILABILITY_ALERT_TEST_PG"));
            if (cs.Host != "127.0.0.1" || cs.Database?.StartsWith("movevn_availability_test_", StringComparison.Ordinal) != true)
                throw new InvalidOperationException("Use only 127.0.0.1 / movevn_availability_test_* for availability tests.");
            cs.SearchPath = schema + ",public"; connectionString = cs.ConnectionString;
        }
        public AppDbContext Context() => new(new DbContextOptionsBuilder<AppDbContext>().UseNpgsql(connectionString).Options);
        public VehicleAvailabilityAlertService Service(AppDbContext db) => new(new VehicleAvailabilityAlertRepository(db), new UnitOfWork(db), new VehicleAvailabilityAlertTests.Realtime(), NullLogger<VehicleAvailabilityAlertService>.Instance);
        public static async Task<Fixture> CreateAsync()
        {
            var f = new Fixture();
            try
            {
                await using var db = f.Context();
                await db.Database.ExecuteSqlRawAsync($"CREATE SCHEMA \"{f.schema}\"");
                await db.Database.ExecuteSqlRawAsync(db.Database.GenerateCreateScript());
                db.Users.AddRange(new User { Id = 1, Email = "customer@example.test", Status = "Active" },
                    new User { Id = 2, Email = "owner@example.test", Status = "Active" }, new User { Id = 3, Email = "other@example.test", Status = "Active" });
                db.VehicleBrand.Add(new() { Id = 1, Name = "Honda", VehicleType = "Car" });
                db.VehicleModel.Add(new() { Id = 1, BrandId = 1, Name = "City" });
                db.Vehicles.Add(new() { Id = 10, OwnerId = 2, BrandId = 1, ModelId = 1, Status = VehicleStatus.Approved });
                await db.SaveChangesAsync(); // The SQL admission guard must read a durable approved vehicle.
                db.Bookings.Add(new() { Id = 1, BookingCode = "BUSY-1", VehicleId = 10, OwnerId = 2, CustomerId = 3, StartDate = f.Start, EndDate = f.End, Status = "Confirmed" });
                await db.SaveChangesAsync(); return f;
            }
            catch { await f.DisposeAsync(); throw; }
        }
        public async ValueTask DisposeAsync()
        {
            await using var db = Context();
            await db.Database.ExecuteSqlRawAsync($"DROP SCHEMA IF EXISTS \"{schema}\" CASCADE");
        }
    }
}
