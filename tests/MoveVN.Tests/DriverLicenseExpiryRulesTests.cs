using System.Reflection;
using System.Text.Json;
using FluentAssertions;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Logging.Abstractions;
using MoveVN.Application.Common.Errors;
using MoveVN.Application.Common.Exceptions;
using MoveVN.Application.Common.Helpers;
using MoveVN.Application.Modules.Bookings.Interfaces;
using MoveVN.Application.Modules.Bookings.Services;
using MoveVN.Application.Modules.DriverLicenses;
using MoveVN.Application.Modules.Notifications.DTOs;
using MoveVN.Application.Modules.Notifications.Interfaces;
using MoveVN.Domain.Entities;
using MoveVN.Infrastructure.Persistence;
using MoveVN.Infrastructure.Services;
using MoveVN.Infrastructure.Services.Assistant;

namespace MoveVN.Tests;

public class DriverLicenseExpiryRulesTests
{
    private static readonly DateOnly Today = new(2026, 12, 9);

    [Theory]
    [InlineData(-1, "Expired")]
    [InlineData(0, "ExpiringSoon")]
    [InlineData(1, "ExpiringSoon")]
    [InlineData(30, "ExpiringSoon")]
    [InlineData(31, "Valid")]
    public void ExpiryDate_IsValidThroughItsCalendarDay(int days, string expected)
        => DriverLicenseExpiryRules.Evaluate(Today.AddDays(days), "FixedDate", Today).ToString().Should().Be(expected);

    [Fact]
    public void MissingDateAndUnlimited_DoNotBlockBookings()
    {
        DriverLicenseExpiryRules.Evaluate(null, null, Today).Should().Be(DriverLicenseExpiryState.Unknown);
        DriverLicenseExpiryRules.Evaluate(null, "FixedDate", Today).Should().Be(DriverLicenseExpiryState.Unknown);
        DriverLicenseExpiryRules.Evaluate(null, "unlimited", Today).Should().Be(DriverLicenseExpiryState.Unlimited);
        foreach (var license in new[]
        {
            new CustomerDriverLicense(),
            new CustomerDriverLicense { LicenseExpiryStatus = "Unlimited" },
            new CustomerDriverLicense { LicenseExpiryDate = DriverLicenseExpiryRules.TodayVietnam() }
        })
            ((Action)(() => BookingEligibilityRules.EnsureLicenseNotExpired(license))).Should().NotThrow();
    }

    [Fact]
    public void RenewalBypassesCooldown_ButPendingStillBlocks()
    {
        var now = DateTime.UtcNow;
        DriverLicenseCooldown.Evaluate(now, "Verified", false, now, isExpired: true).IsAllowed.Should().BeTrue();
        DriverLicenseCooldown.Evaluate(now, "Verified", true, now, isExpired: true).IsAllowed.Should().BeFalse();
        DriverLicenseCooldown.Evaluate(now, "Verified", false, now).IsAllowed.Should().BeFalse();
    }

    [Fact]
    public async Task AssistantPreflight_BlocksOnlyTheExpiredVehicleType()
    {
        using var db = CreateDb();
        db.CustomerProfiles.Add(new CustomerProfile { UserId = 1, NationalIdVerified = true, DriverLicenseVerified = true });
        db.Vehicles.AddRange(
            new Vehicle { Id = 1, OwnerId = 2, VehicleType = "Car", Status = "Approved" },
            new Vehicle { Id = 2, OwnerId = 2, VehicleType = "Motorbike", Status = "Approved" });
        db.CustomerDriverLicenses.AddRange(
            new CustomerDriverLicense { UserId = 1, VehicleType = "Car", LicenseExpiryDate = DriverLicenseExpiryRules.TodayVietnam().AddDays(-1) },
            new CustomerDriverLicense { UserId = 1, VehicleType = "Motorbike", LicenseExpiryStatus = "Unlimited" });
        await db.SaveChangesAsync();
        var bookings = DispatchProxy.Create<IBookingRepository, BookingProxy>();
        var preflight = new BookingPreflightService(db, bookings);

        var error = await Assert.ThrowsAsync<AppException>(() => preflight.ValidateAsync(1, 1, default));
        error.ErrorCode.Should().BeSameAs(ErrorCode.DRIVER_LICENSE_EXPIRED);
        await preflight.ValidateAsync(2, 1, default);
        db.CustomerProfiles.Single().DriverLicenseVerified.Should().BeTrue();
    }

    [Fact]
    public async Task Reminders_UseStableKeysAcrossRunsAndSkipUnknownUnlimitedAndInactiveUsers()
    {
        using var db = CreateDb();
        db.Users.AddRange(new User { Id = 1, Status = "Active" }, new User { Id = 2, Status = "Inactive" });
        db.CustomerDriverLicenses.AddRange(
            new CustomerDriverLicense { Id = 1, UserId = 1, VehicleType = "Car", VerificationRequestId = 10, LicenseExpiryDate = Today.AddDays(20) },
            new CustomerDriverLicense { Id = 2, UserId = 1, VehicleType = "Motorbike", LicenseExpiryDate = Today.AddDays(-1) },
            new CustomerDriverLicense { Id = 3, UserId = 1, VehicleType = "Car", LicenseExpiryDate = Today.AddDays(31) },
            new CustomerDriverLicense { Id = 4, UserId = 1, VehicleType = "Motorbike", LicenseExpiryStatus = "Unlimited" },
            new CustomerDriverLicense { Id = 5, UserId = 1, VehicleType = "Car" },
            new CustomerDriverLicense { Id = 6, UserId = 2, VehicleType = "Car", LicenseExpiryDate = Today.AddDays(-1) });
        await db.SaveChangesAsync();
        var notifications = DispatchProxy.Create<INotificationService, NotificationProxy>();
        var requests = ((NotificationProxy)notifications).Requests;
        var service = new DriverLicenseExpiryReminderService(db, notifications, NullLogger<DriverLicenseExpiryReminderService>.Instance);

        await service.SendRemindersAsync(default, Today);
        requests.Should().HaveCount(2);
        requests[0].DeduplicationKey.Should().EndWith(":30");
        requests[1].DeduplicationKey.Should().EndWith(":expired");
        using (var meta = JsonDocument.Parse(requests[0].DataJson!))
            meta.RootElement.GetProperty("targetPath").GetString().Should().Be("/account/verification/drivers-license?vehicleType=Car");

        await new DriverLicenseExpiryReminderService(db, notifications, NullLogger<DriverLicenseExpiryReminderService>.Instance)
            .SendRemindersAsync(default, Today);
        requests[2].DeduplicationKey.Should().Be(requests[0].DeduplicationKey);
        requests[3].DeduplicationKey.Should().Be(requests[1].DeduplicationKey);

        requests.Clear();
        await service.SendRemindersAsync(default, Today.AddDays(13));
        requests.Single(x => x.DeduplicationKey!.StartsWith("driver-license-expiry:1:")).DeduplicationKey.Should().EndWith(":7");

        // A renewed date no longer belongs in the reminder query.
        db.CustomerDriverLicenses.Single(x => x.Id == 1).LicenseExpiryDate = Today.AddYears(10);
        await db.SaveChangesAsync();
        requests.Clear();
        await service.SendRemindersAsync(default, Today);
        requests.Should().ContainSingle().Which.DeduplicationKey.Should().EndWith(":expired");
    }

    private static AppDbContext CreateDb() => new(new DbContextOptionsBuilder<AppDbContext>()
        .UseInMemoryDatabase(Guid.NewGuid().ToString()).Options);

    public class BookingProxy : DispatchProxy
    {
        protected override object? Invoke(MethodInfo? method, object?[]? args)
            => method?.Name == "GetRestrictionAsync"
                ? Task.FromResult(BookingRestriction.None) : throw new NotSupportedException(method?.Name);
    }

    public class NotificationProxy : DispatchProxy
    {
        public List<CreateNotificationRequest> Requests { get; } = [];
        protected override object? Invoke(MethodInfo? method, object?[]? args)
        {
            if (method?.Name != "CreateAsync") throw new NotSupportedException(method?.Name);
            Requests.Add((CreateNotificationRequest)args![0]!);
            return Task.FromResult(new NotificationResponse());
        }
    }
}
