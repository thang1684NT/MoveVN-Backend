using System.Text.Json;
using Microsoft.EntityFrameworkCore;
using MoveVN.Application.Common.Exceptions;
using MoveVN.Domain.Entities;

namespace MoveVN.Tests;

public partial class VehicleAvailabilityAlertTests
{
    [Theory]
    [InlineData("Pending", false)]
    [InlineData("Approved", false)]
    [InlineData("DepositPaid", false)]
    [InlineData("Confirmed", false)]
    [InlineData("InProgress", false)]
    [InlineData("Returning", false)]
    [InlineData("Cancelled", true)]
    [InlineData("Rejected", true)]
    [InlineData("Expired", true)]
    public async Task Alert_follows_the_booking_state_matrix_for_other_renters(string bookingStatus, bool shouldNotify)
    {
        await using var db = await Db(); var alert = Alert(); db.VehicleAvailabilityAlerts.Add(alert);
        db.Bookings.Add(new() { VehicleId = 10, CustomerId = 3, StartDate = Start, EndDate = Start.AddDays(1), Status = bookingStatus });
        await db.SaveChangesAsync(); var created = alert.CreatedAt;
        var notification = await Service(db).ProcessAsync(alert, Start.AddDays(-1), default); await db.SaveChangesAsync();
        db.ChangeTracker.Clear(); var persisted = await db.VehicleAvailabilityAlerts.SingleAsync();
        Assert.Equal(shouldNotify ? AvailabilityAlertStatus.Notified : AvailabilityAlertStatus.Active, persisted.Status);
        Assert.Equal(created, persisted.CreatedAt);
        Assert.Equal(shouldNotify ? 1 : 0, await db.Notifications.CountAsync()); Assert.Equal(shouldNotify, notification is not null);
        if (shouldNotify) Assert.Equal(Start.AddDays(-1), persisted.ClosedAt); else Assert.Null(persisted.ClosedAt);
    }

    [Theory]
    [InlineData("Pending")]
    [InlineData("Approved")]
    [InlineData("DepositPaid")]
    [InlineData("Confirmed")]
    [InlineData("InProgress")]
    [InlineData("Returning")]
    public async Task Every_active_own_booking_stops_following_without_notification(string status)
    {
        await using var db = await Db(); var alert = Alert(); db.VehicleAvailabilityAlerts.Add(alert);
        db.Bookings.Add(new() { VehicleId = 10, CustomerId = 1, StartDate = Start.AddHours(2), EndDate = Start.AddHours(3), Status = status });
        await db.SaveChangesAsync();
        Assert.Null(await Service(db).ProcessAsync(alert, Start.AddDays(-1), default)); await db.SaveChangesAsync();
        db.ChangeTracker.Clear(); Assert.Equal(AvailabilityAlertStatus.Booked, (await db.VehicleAvailabilityAlerts.SingleAsync()).Status);
        Assert.Empty(db.Notifications);
    }

    [Theory]
    [InlineData("Returned", -30, false)]
    [InlineData("Returned", -60, true)]
    [InlineData("Returned", -120, true)]
    [InlineData("Completed", -30, false)]
    [InlineData("Completed", -60, true)]
    [InlineData("Completed", -120, true)]
    public async Task Actual_checkout_releases_the_vehicle_only_after_its_preparation_hour(string status, int returnMinutes, bool notify)
    {
        await using var db = await Db(); var alert = Alert();
        db.Bookings.Add(new() { Id = 20, VehicleId = 10, CustomerId = 3, Status = status, StartDate = Start.AddDays(-1), EndDate = Start.AddHours(12) });
        db.InspectionReports.Add(new() { BookingId = 20, Type = "CheckOut", ActualReturnAt = Start.AddMinutes(returnMinutes) });
        await db.SaveChangesAsync();
        Assert.Equal(notify, await Service(db).ProcessAsync(alert, Start.AddDays(-2), default) is not null);
        Assert.Equal(notify ? AvailabilityAlertStatus.Notified : AvailabilityAlertStatus.Active, alert.Status);
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public async Task Actual_early_handover_overrides_a_later_scheduled_pickup(bool handedOverEarly)
    {
        await using var db = await Db(); var alert = Alert();
        db.Bookings.Add(new() { Id = 20, VehicleId = 10, CustomerId = 3, Status = "InProgress", StartDate = Start.AddDays(2), EndDate = Start.AddDays(3) });
        if (handedOverEarly) db.BookingStatusHistory.Add(new() { BookingId = 20, ToStatus = "InProgress", CreatedAt = Start.AddHours(12) });
        await db.SaveChangesAsync();
        Assert.Equal(!handedOverEarly, await Service(db).ProcessAsync(alert, Start.AddDays(-1), default) is not null);
    }

    [Theory]
    [InlineData(-61, true)]
    [InlineData(-60, true)]
    [InlineData(-59, false)]
    public async Task Return_exactly_one_hour_before_the_next_pickup_is_allowed(int gapMinutes, bool notify)
    {
        await using var db = await Db(); var alert = Alert();
        var nextPickup = Start.AddDays(1).AddHours(1); alert.EndDate = nextPickup.AddMinutes(gapMinutes);
        db.Bookings.Add(new() { VehicleId = 10, CustomerId = 3, Status = "DepositPaid", StartDate = nextPickup, EndDate = nextPickup.AddDays(1) });
        await db.SaveChangesAsync();
        Assert.Equal(notify, await Service(db).ProcessAsync(alert, Start.AddDays(-1), default) is not null);
    }

    [Theory]
    [InlineData(0, true)]
    [InlineData(1, false)]
    public async Task Return_at_Vietnam_midnight_does_not_occupy_the_following_blocked_day(int extraTicks, bool notify)
    {
        await using var db = await Db(); var alert = Alert();
        var midnightUtc = Start.Date.AddHours(17); alert.EndDate = midnightUtc.AddTicks(extraTicks);
        var followingDay = DateOnly.FromDateTime(midnightUtc.AddHours(7));
        db.BlockedDates.Add(new() { VehicleId = 10, StartDate = followingDay, EndDate = followingDay }); await db.SaveChangesAsync();
        Assert.Equal(notify, await Service(db).ProcessAsync(alert, Start.AddDays(-1), default) is not null);
    }

    [Theory]
    [InlineData("vehicle")]
    [InlineData("recipient")]
    [InlineData("owner")]
    public async Task Temporarily_ineligible_registration_resumes_when_the_condition_recovers(string condition)
    {
        await using var db = await Db(); var alert = Alert(); var service = Service(db);
        var vehicle = await db.Vehicles.SingleAsync();
        var user = await db.Users.SingleAsync(x => x.Id == (condition == "owner" ? 2 : 1));
        if (condition == "vehicle") vehicle.Status = VehicleStatus.Hidden; else user.Status = "Suspended";
        await db.SaveChangesAsync(); Assert.Null(await service.ProcessAsync(alert, Start.AddDays(-1), default));
        Assert.Equal(AvailabilityAlertStatus.Active, alert.Status); Assert.Null(alert.ClosedAt);
        vehicle.Status = VehicleStatus.Approved; user.Status = "Active"; await db.SaveChangesAsync();
        Assert.NotNull(await service.ProcessAsync(alert, Start.AddDays(-1), default));
        Assert.Equal(AvailabilityAlertStatus.Notified, alert.Status);
    }

    [Fact]
    public async Task A_block_on_another_vehicle_does_not_block_the_subscribed_vehicle()
    {
        await using var db = await Db(); var alert = Alert();
        db.BlockedDates.Add(new() { VehicleId = 99, StartDate = DateOnly.FromDateTime(Start), EndDate = DateOnly.FromDateTime(Start.AddDays(2)) });
        db.Bookings.Add(new() { VehicleId = 99, CustomerId = 3, Status = "Confirmed", StartDate = Start, EndDate = Start.AddDays(2) });
        await db.SaveChangesAsync(); Assert.NotNull(await Service(db).ProcessAsync(alert, Start.AddDays(-1), default));
    }

    [Fact]
    public async Task One_renters_booking_closes_only_their_subscription_and_keeps_others_waiting()
    {
        await using var db = await Db(); var own = Alert(); var other = Alert(3);
        db.VehicleAvailabilityAlerts.AddRange(own, other);
        var booking = new Booking { VehicleId = 10, CustomerId = 1, Status = "Pending", StartDate = Start, EndDate = Start.AddDays(1) };
        db.Bookings.Add(booking); await db.SaveChangesAsync(); var service = Service(db);
        Assert.Null(await service.ProcessAsync(own, Start.AddDays(-1), default));
        Assert.Null(await service.ProcessAsync(other, Start.AddDays(-1), default));
        Assert.Equal(AvailabilityAlertStatus.Booked, own.Status); Assert.Equal(AvailabilityAlertStatus.Active, other.Status);
        booking.Status = "Cancelled"; await db.SaveChangesAsync();
        Assert.Null(await service.ProcessAsync(own, Start.AddDays(-1), default));
        var notification = await service.ProcessAsync(other, Start.AddDays(-1), default); await db.SaveChangesAsync();
        Assert.Equal(3, notification!.UserId); Assert.Single(db.Notifications);
    }

    [Fact]
    public async Task Repeated_processing_preserves_the_original_closed_time_and_notification()
    {
        await using var db = await Db(); var alert = Alert(); db.VehicleAvailabilityAlerts.Add(alert); await db.SaveChangesAsync();
        var service = Service(db); var notification = await service.ProcessAsync(alert, Start.AddDays(-1), default); await db.SaveChangesAsync();
        var closed = alert.ClosedAt;
        Assert.Null(await service.ProcessAsync(alert, Start.AddHours(-1), default)); await db.SaveChangesAsync();
        db.ChangeTracker.Clear(); Assert.Equal(closed, (await db.VehicleAvailabilityAlerts.SingleAsync()).ClosedAt);
        Assert.Equal(notification!.Id, (await db.Notifications.SingleAsync()).Id);
    }

    [Fact]
    public async Task Pagination_has_no_duplicates_or_cross_account_results_and_clamps_bad_sizes()
    {
        await using var db = await Db();
        for (var i = 0; i < 61; i++) { var item = Alert(); item.StartDate = Start.AddMinutes(i); item.EndDate = Start.AddDays(1).AddMinutes(i); db.VehicleAvailabilityAlerts.Add(item); }
        db.VehicleAvailabilityAlerts.Add(Alert(3)); await db.SaveChangesAsync(); var service = Service(db);
        var first = await service.ListAsync(1, 10, 1, 50, default); var second = await service.ListAsync(1, 10, 2, 50, default);
        Assert.Equal(61, first.TotalCount); Assert.Equal(50, first.Items.Count); Assert.Equal(11, second.Items.Count);
        Assert.Equal(61, first.Items.Concat(second.Items).Select(x => x.Id).Distinct().Count());
        var clamped = await service.ListAsync(1, 10, -1, 0, default);
        Assert.Equal(1, clamped.Page); Assert.Equal(1, clamped.PageSize); Assert.Single(clamped.Items);
        var oversized = await service.ListAsync(1, 10, 1, 5000, default); Assert.Equal(50, oversized.PageSize);
    }

    [Fact]
    public async Task Notification_preserves_Vietnam_time_and_both_exact_instants_across_UTC_midnight()
    {
        await using var db = await Db(); var alert = Alert(); alert.Id = 25;
        alert.StartDate = Start.Date.AddHours(17.5); alert.EndDate = alert.StartDate.AddDays(1);
        var item = await Service(db).ProcessAsync(alert, Start.AddDays(-1), default);
        using var json = JsonDocument.Parse(item!.DataJson!);
        Assert.Equal(alert.StartDate, json.RootElement.GetProperty("startDate").GetDateTime());
        Assert.Equal(alert.EndDate, json.RootElement.GetProperty("endDate").GetDateTime());
        Assert.Contains("00:30", item.Body); Assert.Contains("giờ Việt Nam", item.Body);
        Assert.Equal(25, json.RootElement.GetProperty("availabilityAlertId").GetInt64());
    }
}
