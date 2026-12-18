using System.Reflection;
using FluentAssertions;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Logging.Abstractions;
using MoveVN.Application.Common.Exceptions;
using MoveVN.Application.Common.Interfaces;
using MoveVN.Application.Interfaces;
using MoveVN.Application.Modules.Auth.Interfaces;
using MoveVN.Application.Modules.Notifications.DTOs;
using MoveVN.Application.Modules.Notifications.Services;
using MoveVN.Application.Modules.SystemConfigs.Interfaces;
using MoveVN.Domain.Entities;
using MoveVN.Infrastructure.Persistence;
using MoveVN.Infrastructure.Persistence.Repositories;
using MoveVN.Infrastructure.Services;

namespace MoveVN.Tests;

public class NotificationDeliveryRegressionTests
{
    private sealed class Fixture : IDisposable
    {
        public AppDbContext Db { get; } = new(new DbContextOptionsBuilder<AppDbContext>()
            .UseInMemoryDatabase("notification-delivery-" + Guid.NewGuid()).Options);
        public bool RealtimeFails, EmailFails;
        public HashSet<long> QueuedEmails { get; } = [];
        public NotificationService Service { get; }
        public Fixture()
        {
            Db.Users.AddRange(new User { Id = 1, Status = "Active", Email = "active@example.invalid" },
                new User { Id = 2, Status = "Suspended", Email = "suspended@example.invalid" },
                new User { Id = 3, Status = "Deleted", Email = "deleted@example.invalid" });
            Db.Roles.Add(new Role { Id = 1, Name = "Customer" });
            Db.UserRoles.AddRange(Enumerable.Range(1, 3).Select(id => new UserRole { UserId = id, RoleId = 1 }));
            Db.SaveChanges();
            var realtime = DeliveryTestProxy.Create<INotificationRealtimeDispatcher>((_, _) =>
                RealtimeFails ? Task.FromException(new InvalidOperationException("Realtime unavailable")) : Task.CompletedTask);
            var email = DeliveryTestProxy.Create<IEmailSender>((method, args) => {
                if (EmailFails) throw new InvalidOperationException("Email queue unavailable");
                if (method.Name == "SendNotificationOnceAsync") QueuedEmails.Add((long)args![0]!);
                return Task.CompletedTask;
            });
            Service = new NotificationService(
                DeliveryTestProxy.Create<ICurrentUserContext>((_, _) => (long?)1), new UserRepository(Db, null!),
                new NotificationRepository(Db), realtime, email,
                DeliveryTestProxy.Create<ISystemConfigService>((_, _) => Task.FromResult(true)),
                DeliveryTestProxy.Create<IBroadcastNotificationLogService>((_, _) => Task.CompletedTask),
                DeliveryTestProxy.Create<IEmailAccountResolver>((_, _) =>
                    Task.FromResult<EmailAccount?>(new EmailAccount { Id = 1, IsActive = true, DailyQuota = 100 })));
        }
        public void Dispose() => Db.Dispose();
    }

    [Theory]
    [InlineData("ByRole")]
    [InlineData("ByUser")]
    [InlineData("Unexpected")]
    public async Task Empty_or_unknown_target_is_rejected_without_creating_any_notification(string target)
    {
        using var fx = new Fixture();
        var action = () => fx.Service.BroadcastAsync(new() { Title = "Audit", Body = "Body", TargetType = target });
        await action.Should().ThrowAsync<AppException>();
        (await fx.Db.Notifications.CountAsync()).Should().Be(0);
    }

    [Theory]
    [InlineData("All")]
    [InlineData("ByRole")]
    [InlineData("ByUser")]
    public async Task Every_target_mode_excludes_suspended_and_deleted_accounts(string target)
    {
        using var fx = new Fixture();
        var result = await fx.Service.BroadcastAsync(new() { Title = "Audit", Body = "Body", TargetType = target,
            TargetRoles = ["Customer"], TargetUserIds = [1, 2, 3] });
        result.TotalTargeted.Should().Be(1);
        (await fx.Db.Notifications.SingleAsync()).UserId.Should().Be(1);
    }

    [Fact]
    public async Task Invalid_roles_ids_and_channels_do_not_expand_the_audience()
    {
        using var fx = new Fixture();
        foreach (var request in new[] {
            new BroadcastNotificationRequest { Title = "Audit", Body = "Body", TargetType = "ByRole", TargetRoles = ["Customer", "Unknown"] },
            new BroadcastNotificationRequest { Title = "Audit", Body = "Body", TargetType = "ByUser", TargetUserIds = [0] },
            new BroadcastNotificationRequest { Title = "Audit", Body = "Body", Channel = "Invalid" } })
            await ((Func<Task>)(async () => await fx.Service.BroadcastAsync(request))).Should().ThrowAsync<AppException>();
        (await fx.Db.Notifications.CountAsync()).Should().Be(0);
    }

    [Fact]
    public async Task Email_only_broadcast_counts_opt_out_and_missing_addresses_as_skipped()
    {
        using var fx = new Fixture();
        fx.Db.Users.AddRange(new User { Id = 4, Status = "Active", Email = "" },
            new User { Id = 5, Status = "Active", Email = "opted-out@example.invalid" });
        fx.Db.Set<NotificationPreference>().Add(new() { UserId = 5, EmailEnabled = false });
        await fx.Db.SaveChangesAsync();

        var result = await fx.Service.BroadcastAsync(new()
        {
            Title = "Maintenance", Body = "Test announcement", Channel = "Email", EmailAccountId = 1
        });

        result.TotalTargeted.Should().Be(3);
        result.SuccessCount.Should().Be(1);
        result.EmailQueuedCount.Should().Be(1);
        result.EmailSkippedCount.Should().Be(2);
        result.SkippedCount.Should().Be(2);
        result.FailedCount.Should().Be(0);
        result.InAppCreatedCount.Should().Be(0);
    }

    [Fact]
    public async Task Both_channels_preserve_inbox_delivery_when_email_queue_fails()
    {
        using var fx = new Fixture { EmailFails = true };
        var result = await fx.Service.BroadcastAsync(new()
        {
            Title = "Maintenance", Body = "Test announcement", Channel = "Both", EmailAccountId = 1
        });
        result.FailedCount.Should().Be(1);
        result.InAppCreatedCount.Should().Be(1);
        result.EmailQueuedCount.Should().Be(0);
        (await fx.Db.Notifications.CountAsync()).Should().Be(1);
    }

    [Fact]
    public async Task Realtime_failure_does_not_block_email_or_mark_broadcast_as_failed()
    {
        using var fx = new Fixture { RealtimeFails = true };
        var saved = await fx.Service.CreateAsync(Request());
        fx.QueuedEmails.Should().BeEmpty();
        await fx.Service.EnsureEmailQueuedAsync(1, saved.Id);
        fx.QueuedEmails.Should().ContainSingle().Which.Should().Be(saved.Id);
        (await fx.Db.Notifications.SingleAsync()).EmailQueuePending.Should().BeTrue();
        var result = await fx.Service.BroadcastAsync(new() { Title = "Broadcast", Body = "Body" });
        result.SuccessCount.Should().Be(1);
        result.FailedCount.Should().Be(0);
    }

    [Fact]
    public async Task Failed_enqueue_is_durable_and_can_be_recovered_without_a_second_inbox_entry()
    {
        using var fx = new Fixture { EmailFails = true };
        await fx.Service.CreateAsync(Request());
        var saved = await fx.Db.Notifications.SingleAsync();
        saved.EmailQueuePending.Should().BeTrue();
        await ((Func<Task>)(() => fx.Service.EnsureEmailQueuedAsync(saved.UserId, saved.Id))).Should().ThrowAsync<InvalidOperationException>();
        fx.EmailFails = false;
        await fx.Service.EnsureEmailQueuedAsync(saved.UserId, saved.Id);
        await fx.Service.CreateAsync(Request());
        fx.QueuedEmails.Should().ContainSingle().Which.Should().Be(saved.Id);
        (await fx.Db.Notifications.CountAsync()).Should().Be(1);
    }

    [Fact]
    public async Task Recovery_does_not_backfill_historical_notifications()
    {
        using var fx = new Fixture();
        fx.Db.Notifications.Add(new() { UserId = 1, Channel = "Both", DeduplicationKey = "audit:delivery", EmailQueuePending = false });
        await fx.Db.SaveChangesAsync();
        var old = await fx.Db.Notifications.SingleAsync();
        await fx.Service.EnsureEmailQueuedAsync(1, old.Id);
        await fx.Service.CreateAsync(Request());
        fx.QueuedEmails.Should().BeEmpty();
    }

    private static CreateNotificationRequest Request() => new() {
        UserId = 1, Type = "Booking", Title = "Audit", Body = "Body", Channel = "Both", DeduplicationKey = "audit:delivery" };

    [Fact]
    public async Task DriverLicenseReminders_PersistDeduplicationAcrossScansAndExpiryWindows()
    {
        using var fx = new Fixture();
        var expiry = new DateOnly(2027, 1, 8);
        var license = new CustomerDriverLicense { UserId = 1, VehicleType = "Car", LicenseExpiryDate = expiry };
        fx.Db.CustomerDriverLicenses.Add(license);
        await fx.Db.SaveChangesAsync();
        foreach (var days in new[] { 30, 30, 7, 7, 1, 0, -1, -2 })
        {
            var scan = new DriverLicenseExpiryReminderService(fx.Db, fx.Service, NullLogger<DriverLicenseExpiryReminderService>.Instance);
            await scan.SendRemindersAsync(default, expiry.AddDays(-days));
        }
        var reminders = await fx.Db.Notifications.ToListAsync();
        reminders.Should().HaveCount(4);
        reminders.Select(x => x.DeduplicationKey).Should().OnlyHaveUniqueItems();
        reminders.Should().OnlyContain(x => x.Type == "DriverLicenseExpiry" && x.Channel == "InApp");

        license.VerificationRequestId++;
        await fx.Db.SaveChangesAsync();
        await new DriverLicenseExpiryReminderService(fx.Db, fx.Service, NullLogger<DriverLicenseExpiryReminderService>.Instance)
            .SendRemindersAsync(default, expiry.AddDays(2));
        (await fx.Db.Notifications.CountAsync()).Should().Be(4);
    }
}

public class DeliveryTestProxy : DispatchProxy
{
    private Func<MethodInfo, object?[]?, object?> _handler = null!;
    protected override object? Invoke(MethodInfo? method, object?[]? args) => _handler(method!, args);
    public static T Create<T>(Func<MethodInfo, object?[]?, object?> handler) where T : class
    {
        var instance = DispatchProxy.Create<T, DeliveryTestProxy>();
        ((DeliveryTestProxy)(object)instance)._handler = handler;
        return instance;
    }
}
