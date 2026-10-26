using System.Text.Json;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Logging.Abstractions;
using MoveVN.Application.Common.Exceptions;
using MoveVN.Application.Common.Interfaces;
using MoveVN.Application.Modules.Notifications.DTOs;
using MoveVN.Domain.Entities;
using MoveVN.Infrastructure.Persistence;
using MoveVN.Application.Modules.AvailabilityAlerts.Services;
using MoveVN.Infrastructure.Persistence.Repositories;

namespace MoveVN.Tests;

public partial class VehicleAvailabilityAlertTests
{
    private static DateTime Start => DateTime.UtcNow.Date.AddDays(10).AddHours(3);
    private static VehicleAvailabilityAlert Alert(long userId = 1) => new() { UserId = userId, VehicleId = 10, StartDate = Start, EndDate = Start.AddDays(1) };
    private static VehicleAvailabilityAlertService Service(AppDbContext db) => new(new VehicleAvailabilityAlertRepository(db), new UnitOfWork(db), new Realtime(), NullLogger<VehicleAvailabilityAlertService>.Instance);
    private static async Task<AppDbContext> Db()
    {
        var db = new AppDbContext(new DbContextOptionsBuilder<AppDbContext>().UseInMemoryDatabase(Guid.NewGuid().ToString()).Options);
        db.Users.AddRange(new User { Id = 1, Status = "Active" }, new User { Id = 2, Status = "Active" }, new User { Id = 3, Status = "Active" });
        db.VehicleBrand.Add(new() { Id = 1, Name = "Honda", VehicleType = "Car" });
        db.VehicleModel.Add(new() { Id = 1, BrandId = 1, Name = "City" });
        db.Vehicles.Add(new() { Id = 10, OwnerId = 2, BrandId = 1, ModelId = 1, Status = VehicleStatus.Approved });
        await db.SaveChangesAsync();
        return db;
    }

    [Theory]
    [InlineData(-1, 24)]
    [InlineData(0, 24)]
    [InlineData(1, 1)]
    [InlineData(2, 1)]
    public void Invalid_periods_are_rejected_before_database_work(int fromHours, int toHours)
    {
        var now = Start;
        Assert.Throws<AppException>(() => VehicleAvailabilityAlertService.ValidatePeriod(now.AddHours(fromHours), now.AddHours(toHours), now));
    }

    [Fact]
    public async Task Missing_dates_return_validation_instead_of_time_zone_overflow()
    {
        await using var db = await Db();
        await Assert.ThrowsAsync<AppException>(() => Service(db).RegisterAsync(1, 10, default, default, default));
    }

    [Fact]
    public async Task Cannot_subscribe_to_own_hidden_or_missing_vehicle()
    {
        await using var db = await Db();
        var service = Service(db);
        await Assert.ThrowsAsync<AppException>(() => service.RegisterAsync(2, 10, Start, Start.AddDays(1), default));
        (await db.Vehicles.SingleAsync()).Status = VehicleStatus.Hidden; await db.SaveChangesAsync();
        await Assert.ThrowsAsync<AppException>(() => service.RegisterAsync(1, 10, Start, Start.AddDays(1), default));
        await Assert.ThrowsAsync<AppException>(() => service.RegisterAsync(1, 999, Start, Start.AddDays(1), default));
        Assert.Empty(db.VehicleAvailabilityAlerts);
    }

    [Fact]
    public async Task Already_free_vehicle_is_not_subscribed_and_existing_subscription_is_idempotent()
    {
        await using var db = await Db(); var service = Service(db);
        var exception = await Assert.ThrowsAsync<AppException>(() => service.RegisterAsync(1, 10, Start, Start.AddDays(1), default));
        Assert.Contains("trống", exception.Errors!.Single());
        var alert = Alert(); db.VehicleAvailabilityAlerts.Add(alert); await db.SaveChangesAsync();
        var repeated = await service.RegisterAsync(1, 10, Start, Start.AddDays(1), default);
        Assert.Equal(alert.Id, repeated.Id); Assert.Single(db.VehicleAvailabilityAlerts);
    }

    [Fact]
    public async Task List_is_private_paginated_and_prioritizes_active_registrations()
    {
        await using var db = await Db(); var own = Alert();
        db.VehicleAvailabilityAlerts.AddRange(own, Alert(3));
        var old = Alert(); old.Status = AvailabilityAlertStatus.Notified; db.VehicleAvailabilityAlerts.Add(old);
        await db.SaveChangesAsync();
        var result = await Service(db).ListAsync(1, null, 1, 1, default);
        Assert.Equal(2, result.TotalCount); Assert.Equal(own.Id, Assert.Single(result.Items).Id);
        Assert.Equal("Honda City", result.Items.Single().VehicleName);
        Assert.Empty((await Service(db).ListAsync(3, 999, 1, 20, default)).Items);
    }

    [Theory]
    [InlineData(AvailabilityAlertStatus.Cancelled)]
    [InlineData(AvailabilityAlertStatus.Expired)]
    [InlineData(AvailabilityAlertStatus.Notified)]
    [InlineData(AvailabilityAlertStatus.Booked)]
    public async Task Terminal_registrations_never_notify_again(string status)
    {
        await using var db = await Db(); var alert = Alert(); alert.Status = status;
        Assert.Null(await Service(db).ProcessAsync(alert, Start.AddDays(-1), default)); Assert.Empty(db.Notifications);
    }

    [Fact]
    public async Task Passed_pickup_expires_without_notification()
    {
        await using var db = await Db(); var alert = Alert();
        Assert.Null(await Service(db).ProcessAsync(alert, Start, default));
        Assert.Equal(AvailabilityAlertStatus.Expired, alert.Status); Assert.Equal(Start, alert.ClosedAt);
    }

    [Fact]
    public async Task Customer_booking_stops_following_without_a_redundant_notification()
    {
        await using var db = await Db(); var alert = Alert();
        db.Bookings.Add(new() { VehicleId = 10, CustomerId = 1, StartDate = Start, EndDate = Start.AddDays(1), Status = "Pending" }); await db.SaveChangesAsync();
        Assert.Null(await Service(db).ProcessAsync(alert, Start.AddDays(-1), default));
        Assert.Equal(AvailabilityAlertStatus.Booked, alert.Status); Assert.Empty(db.Notifications);
    }

    [Fact]
    public async Task A_cancelled_booking_does_not_release_another_booking_or_an_owner_block()
    {
        await using var db = await Db(); var alert = Alert(); var service = Service(db);
        db.Bookings.Add(new() { Id = 1, VehicleId = 10, CustomerId = 3, StartDate = Start, EndDate = Start.AddDays(1), Status = "Cancelled" });
        var other = new Booking { Id = 2, VehicleId = 10, CustomerId = 3, StartDate = Start, EndDate = Start.AddDays(1), Status = "Confirmed" };
        db.Bookings.Add(other); await db.SaveChangesAsync();
        Assert.Null(await service.ProcessAsync(alert, Start.AddDays(-1), default));
        other.Status = "Cancelled";
        var block = new BlockedDate { VehicleId = 10, StartDate = DateOnly.FromDateTime(Start.AddHours(7)), EndDate = DateOnly.FromDateTime(Start.AddDays(1).AddHours(7)) };
        db.BlockedDates.Add(block); await db.SaveChangesAsync();
        Assert.Null(await service.ProcessAsync(alert, Start.AddDays(-1), default));
        db.BlockedDates.Remove(block); await db.SaveChangesAsync();
        var notification = await service.ProcessAsync(alert, Start.AddDays(-1), default);
        Assert.NotNull(notification); Assert.Equal(AvailabilityAlertStatus.Notified, alert.Status);
        await db.SaveChangesAsync();
        Assert.Null(await service.ProcessAsync(alert, Start.AddDays(-1), default)); Assert.Single(db.Notifications);
    }

    [Fact]
    public async Task Preparation_hour_is_respected()
    {
        await using var db = await Db(); var alert = Alert();
        db.Bookings.Add(new() { VehicleId = 10, CustomerId = 3, StartDate = Start.AddDays(-1), EndDate = Start.AddMinutes(-30), Status = "Confirmed" }); await db.SaveChangesAsync();
        Assert.Null(await Service(db).ProcessAsync(alert, Start.AddDays(-2), default));
        alert.StartDate = Start.AddMinutes(30);
        Assert.NotNull(await Service(db).ProcessAsync(alert, Start.AddDays(-2), default));
    }

    [Theory]
    [InlineData(true, false)]
    [InlineData(false, true)]
    public async Task Hidden_vehicle_or_suspended_recipient_does_not_trigger_alert(bool hideVehicle, bool suspendUser)
    {
        await using var db = await Db(); var alert = Alert();
        if (hideVehicle) (await db.Vehicles.SingleAsync()).Status = VehicleStatus.Hidden;
        if (suspendUser) (await db.Users.SingleAsync(x => x.Id == 1)).Status = "Suspended";
        await db.SaveChangesAsync();
        Assert.Null(await Service(db).ProcessAsync(alert, Start.AddDays(-1), default));
        Assert.Equal(AvailabilityAlertStatus.Active, alert.Status);
    }

    [Fact]
    public async Task Notification_contains_correct_recipient_period_and_safe_vehicle_link()
    {
        await using var db = await Db(); var alert = Alert(); alert.Id = 42;
        var notification = await Service(db).ProcessAsync(alert, Start.AddDays(-1), default);
        Assert.Equal(1, notification!.UserId); Assert.Equal("InApp", notification.Channel);
        Assert.Equal("vehicle-availability:42", notification.DeduplicationKey);
        using var json = JsonDocument.Parse(notification.DataJson!);
        Assert.Equal(10, json.RootElement.GetProperty("vehicleId").GetInt64());
        Assert.Equal(Start, json.RootElement.GetProperty("startDate").GetDateTime());
        Assert.StartsWith("/vehicle/10?", json.RootElement.GetProperty("targetPath").GetString());
        Assert.Contains("không giữ chỗ", notification.Body);
    }

    internal sealed class Realtime : INotificationRealtimeDispatcher
    {
        public bool Fail { get; set; }
        public Task SendCreatedAsync(long userId, NotificationResponse item, int unread, CancellationToken ct = default) =>
            Fail ? Task.FromException(new IOException("Disconnected")) : Task.CompletedTask;
        public Task SendUnreadCountAsync(long userId, int unread, CancellationToken ct = default) => Task.CompletedTask;
    }
}
