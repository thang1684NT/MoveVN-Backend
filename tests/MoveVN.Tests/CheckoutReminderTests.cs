using System.Reflection;
using FluentAssertions;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging.Abstractions;
using MoveVN.Api.Services;
using MoveVN.Application.Modules.Notifications.DTOs;
using MoveVN.Application.Modules.Notifications.Interfaces;
using MoveVN.Domain.Entities;
using MoveVN.Infrastructure.Persistence;

namespace MoveVN.Tests;

public class CheckoutReminderTests
{
    public class NotificationProxy : DispatchProxy
    {
        public List<CreateNotificationRequest> Requests { get; } = [];
        protected override object? Invoke(MethodInfo? method, object?[]? args)
        {
            if (method!.Name != nameof(INotificationService.CreateAsync)) throw new NotSupportedException();
            Requests.Add((CreateNotificationRequest)args![0]!);
            return Task.FromResult(new NotificationResponse());
        }
    }

    [Fact]
    public async Task RepeatedCheckInRejection_NotifiesBothPartiesAndAdminWithoutAcceptingReport()
    {
        using var db = new AppDbContext(new DbContextOptionsBuilder<AppDbContext>().UseInMemoryDatabase(Guid.NewGuid().ToString()).Options);
        var now = DateTime.UtcNow;
        db.Bookings.Add(new Booking { Id = 1, BookingCode = "REVISION", CustomerId = 10, OwnerId = 20, Status = "DepositPaid", StartDate = now.AddHours(-2) });
        var report = new InspectionReport { BookingId = 1, Type = "CheckIn", RequiresRevision = true, Version = 6, CreatedAt = now };
        db.InspectionReports.Add(report);
        db.Users.Add(new User { Id = 60, Email = "admin@example.test", Status = "Active" });
        db.Roles.Add(new Role { Id = 1, Name = "Admin" });
        db.UserRoles.Add(new UserRole { UserId = 60, RoleId = 1 });
        await db.SaveChangesAsync();
        using var provider = new ServiceCollection().BuildServiceProvider();
        var worker = new BookingReminderBackgroundService(provider.GetRequiredService<IServiceScopeFactory>(), NullLogger<BookingReminderBackgroundService>.Instance);
        var notifications = DispatchProxy.Create<INotificationService, NotificationProxy>();
        await worker.SendPickupExceptionsAsync(db, notifications, now, default);
        ((NotificationProxy)notifications).Requests.Select(r => r.UserId).Should().BeEquivalentTo(new long[] { 10, 20, 60 });
        report.RequiresRevision.Should().BeTrue();
        (await db.Bookings.SingleAsync()).Status.Should().Be("DepositPaid");
    }

    [Fact]
    public async Task OverdueReturn_AlertsAffectedCustomerOwnerAndStaff_WithStableDedupeKeys()
    {
        using var db = new AppDbContext(new DbContextOptionsBuilder<AppDbContext>().UseInMemoryDatabase(Guid.NewGuid().ToString()).Options);
        var now = DateTime.UtcNow;
        db.Bookings.AddRange(
            new Booking { Id = 1, BookingCode = "PREV", VehicleId = 1, CustomerId = 10, OwnerId = 20, Status = "InProgress", StartDate = now.AddDays(-2), EndDate = now.AddHours(-1) },
            new Booking { Id = 2, BookingCode = "NEXT", VehicleId = 1, CustomerId = 30, OwnerId = 20, Status = "DepositPaid", StartDate = now.AddMinutes(30), EndDate = now.AddDays(1) },
            new Booking { Id = 3, BookingCode = "STALLED", VehicleId = 2, CustomerId = 40, OwnerId = 50, Status = "Returning", UpdatedAt = now.AddHours(-25), StartDate = now.AddDays(-2), EndDate = now.AddDays(1) });
        db.Users.Add(new User { Id = 60, Email = "staff@example.test", Status = "Active" });
        db.Roles.Add(new Role { Id = 1, Name = "Staff" });
        db.UserRoles.Add(new UserRole { UserId = 60, RoleId = 1 });
        await db.SaveChangesAsync();
        using var provider = new ServiceCollection().BuildServiceProvider();
        var worker = new BookingReminderBackgroundService(provider.GetRequiredService<IServiceScopeFactory>(), NullLogger<BookingReminderBackgroundService>.Instance);
        var notifications = DispatchProxy.Create<INotificationService, NotificationProxy>();
        var capture = (NotificationProxy)notifications;
        await worker.SendReturnExceptionsAsync(db, notifications, now, default);
        var nextAlerts = capture.Requests.Where(r => r.DeduplicationKey!.Contains(":2:PreviousReturnDelayed:")).ToList();
        nextAlerts.Select(r => r.UserId).Should().BeEquivalentTo(new long[] { 20, 30, 60 });
        capture.Requests.Should().Contain(r => r.UserId == 40 && r.DeduplicationKey!.Contains("CheckoutStalled"));
        var keys = capture.Requests.Select(r => r.DeduplicationKey).ToArray();
        capture.Requests.Clear();
        await worker.SendReturnExceptionsAsync(db, notifications, now.AddMinutes(5), default);
        capture.Requests.Select(r => r.DeduplicationKey).Should().BeEquivalentTo(keys);
        capture.Requests.Clear();
        db.InspectionReports.Add(new InspectionReport { BookingId = 1, Type = "CheckOut", ActualReturnAt = now });
        await db.SaveChangesAsync();
        await worker.SendReturnExceptionsAsync(db, notifications, now, default);
        capture.Requests.Should().NotContain(r => r.DeduplicationKey!.Contains("PreviousReturnDelayed"));
    }
}
