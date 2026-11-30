using System.Reflection;
using System.Text.Json;
using FluentAssertions;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging.Abstractions;
using MoveVN.Api.Services;
using MoveVN.Application.Common.Interfaces;
using MoveVN.Application.Interfaces;
using MoveVN.Application.Modules.Notifications.Interfaces;
using MoveVN.Application.Modules.Notifications.Services;
using MoveVN.Application.Modules.SystemConfigs.DTOs;
using MoveVN.Application.Modules.SystemConfigs.Interfaces;
using MoveVN.Domain.Entities;
using MoveVN.Infrastructure.Persistence;
using MoveVN.Infrastructure.Persistence.Repositories;
using MoveVN.Infrastructure.Services;

namespace MoveVN.Tests;

public class BookingReminderEmailTests
{
    private static readonly DateTime Now = new(2026, 10, 8, 6, 0, 0, DateTimeKind.Utc);

    public class UserLookup : DispatchProxy
    {
        public AppDbContext Db { get; set; } = null!;
        protected override object? Invoke(MethodInfo? method, object?[]? args) => method!.Name == "GetByIdAsync"
            ? Db.Users.SingleOrDefaultAsync(u => u.Id == (long)args![0]!, (CancellationToken)args![1]!)
            : throw new NotSupportedException(method.Name);
    }

    public class ConfigLookup : DispatchProxy
    {
        public bool EmailEnabled { get; set; } = true;
        public int ReminderHours { get; set; } = 2;
        protected override object? Invoke(MethodInfo? method, object?[]? args) => method!.Name switch {
            "GetBoolAsync" => Task.FromResult((string)args![0]! == SystemConfigKeys.NotificationEmailEnabled ? EmailEnabled : (bool)args[1]!),
            "GetIntAsync" => Task.FromResult(ReminderHours),
            _ => throw new NotSupportedException(method.Name),
        };
    }

    private class Realtime : INotificationRealtimeDispatcher
    {
        public Task SendCreatedAsync(long userId, MoveVN.Application.Modules.Notifications.DTOs.NotificationResponse notification, int unreadCount, CancellationToken ct = default) => Task.CompletedTask;
        public Task SendUnreadCountAsync(long userId, int unreadCount, CancellationToken ct = default) => Task.CompletedTask;
    }

    private sealed class Fixture : IDisposable
    {
        private readonly ServiceProvider provider;
        private readonly IServiceScope scope;
        public AppDbContext Db { get; }
        public BookingReminderBackgroundService Worker { get; }
        public INotificationService Notifications { get; }
        public ISystemConfigService Config { get; } = DispatchProxy.Create<ISystemConfigService, ConfigLookup>();
        public ConfigLookup Settings => (ConfigLookup)Config;

        public Fixture()
        {
            var name = "booking-reminder-email-" + Guid.NewGuid();
            provider = new ServiceCollection()
                .AddDbContext<AppDbContext>(o => o.UseInMemoryDatabase(name))
                // QueuedEmailSender needs the encryption service for the content preview.
                .AddScoped<IEncryptionService, PassthroughEncryptionService>()
                .BuildServiceProvider();
            scope = provider.CreateScope();
            Db = scope.ServiceProvider.GetRequiredService<AppDbContext>();
            var users = DispatchProxy.Create<IUserRepository, UserLookup>();
            ((UserLookup)users).Db = Db;
            // CreateAsync does not use the current-user or broadcast dependencies.
            Notifications = new NotificationService(null!, users, new NotificationRepository(Db), new Realtime(),
                new QueuedEmailSender(provider.GetRequiredService<IServiceScopeFactory>()), Config, null!, null!);
            Worker = new BookingReminderBackgroundService(provider.GetRequiredService<IServiceScopeFactory>(), NullLogger<BookingReminderBackgroundService>.Instance);
            Db.Users.AddRange(new User { Id = 10, FullName = "Khách hàng", Email = "customer@example.invalid" },
                new User { Id = 20, FullName = "Chủ xe", Email = "owner@example.invalid" },
                new User { Id = 60, FullName = "Nhân viên", Email = "staff@example.invalid", Status = "Active" });
            Db.Roles.Add(new Role { Id = 1, Name = "Staff" });
            Db.UserRoles.Add(new UserRole { UserId = 60, RoleId = 1 });
            Db.SaveChanges();
        }

        public async Task Scan(string type, DateTime? now = null, bool drainEmails = true)
        {
            if (type == "CheckIn") await Worker.SendCheckInRemindersAsync(Db, Notifications, Config, now ?? Now, default);
            else await Worker.SendCheckOutRemindersAsync(Db, Notifications, Config, now ?? Now, default);
            if (drainEmails) await DrainEmails();
        }

        public async Task DrainEmails()
        {
            // Simulate the independent email worker tick. Relational claim/clear behavior is
            // covered by EmailDeliveryStorageTests; this fixture uses EF InMemory.
            foreach (var notification in await Db.Notifications.Where(item => item.EmailQueuePending).ToListAsync())
            {
                await ((INotificationEmailRecovery)Notifications).EnsureEmailQueuedAsync(notification.UserId, notification.Id);
                notification.EmailQueuePending = false;
            }
            await Db.SaveChangesAsync();
        }
        public void Dispose() { scope.Dispose(); provider.Dispose(); }
    }

    private static Booking Booking(long id, string type, DateTime? time = null) => new() {
        Id = id, BookingCode = $"BK-{id}", CustomerId = 10, OwnerId = 20, VehicleId = 1,
        Status = type == "CheckIn" ? "DepositPaid" : "InProgress",
        StartDate = type == "CheckIn" ? time ?? Now.AddHours(1) : Now.AddDays(-1),
        EndDate = type == "CheckOut" ? time ?? Now.AddHours(1) : Now.AddDays(1),
    };

    [Theory]
    [InlineData("CheckIn", "Sắp đến giờ nhận xe")]
    [InlineData("CheckOut", "Sắp đến giờ trả xe")]
    public async Task ScheduledReminder_QueuesEmailAndAppForBothParticipants_OncePerScheduledTime(string type, string title)
    {
        using var f = new Fixture();
        var booking = Booking(1, type); f.Db.Bookings.Add(booking); await f.Db.SaveChangesAsync();
        await f.Scan(type);
        var app = await f.Db.Notifications.OrderBy(n => n.UserId).ToListAsync();
        app.Should().HaveCount(3);
        app.Where(n => n.UserId is 10 or 20).Should().OnlyContain(n => n.Channel == "Both");
        app.Single(n => n.UserId == 60).Channel.Should().Be("InApp");
        app.Should().OnlyContain(n => n.Title == title && !n.IsRead);
        var email = await f.Db.EmailLogs.ToListAsync();
        email.Select(e => e.RecipientEmail).Should().BeEquivalentTo(new[] { "customer@example.invalid", "owner@example.invalid" });
        email.Should().OnlyContain(e => e.EmailType == "BookingReminder" && e.Status == "Pending" && e.AttemptCount == 0);
        foreach (var row in email)
        {
            using var payload = JsonDocument.Parse(row.PayloadJson!);
            payload.RootElement.GetProperty("Title").GetString().Should().Be(title);
            payload.RootElement.GetProperty("Body").GetString().Should().Contain("BK-1").And.Contain("14:00 08/10/2026").And.Contain("giờ Việt Nam");
        }
        using var data = JsonDocument.Parse(app.Single(n => n.UserId == 10).DataJson!);
        data.RootElement.GetProperty("targetPath").GetString().Should().Be("/customer/bookings/1");
        await f.Scan(type, Now.AddMinutes(5));
        (await f.Db.EmailLogs.CountAsync()).Should().Be(2); (await f.Db.Notifications.CountAsync()).Should().Be(3);
        if (type == "CheckIn") booking.StartDate = Now.AddMinutes(90); else booking.EndDate = Now.AddMinutes(90);
        await f.Db.SaveChangesAsync(); await f.Scan(type);
        (await f.Db.EmailLogs.CountAsync()).Should().Be(4); // A changed schedule receives its own reminder.
    }

    [Fact]
    public async Task Reminder_producer_persists_email_intent_for_an_independent_worker()
    {
        using var f = new Fixture();
        f.Db.Bookings.Add(Booking(1, "CheckIn"));
        await f.Db.SaveChangesAsync();
        await f.Scan("CheckIn", drainEmails: false);
        (await f.Db.EmailLogs.CountAsync()).Should().Be(0);
        (await f.Db.Notifications.CountAsync(item => item.EmailQueuePending)).Should().Be(2);
        await f.DrainEmails();
        await f.DrainEmails();
        (await f.Db.EmailLogs.CountAsync()).Should().Be(2);
        (await f.Db.Notifications.AnyAsync(item => item.EmailQueuePending)).Should().BeFalse();
    }

    [Theory]
    [InlineData("CheckIn")]
    [InlineData("CheckOut")]
    public async Task Reminder_ExcludesWrongStatusOutsideWindowAndExistingHandoverReports(string type)
    {
        using var f = new Fixture();
        var valid = Booking(1, type, Now.AddHours(2));
        var early = Booking(2, type, Now.AddHours(2).AddSeconds(1));
        var past = Booking(3, type, Now.AddSeconds(-1));
        var cancelled = Booking(4, type); cancelled.Status = "Cancelled";
        var hasReport = Booking(5, type);
        f.Db.Bookings.AddRange(valid, early, past, cancelled, hasReport);
        f.Db.InspectionReports.Add(new InspectionReport { BookingId = 5, Type = type });
        await f.Db.SaveChangesAsync(); await f.Scan(type);
        (await f.Db.Notifications.ToListAsync()).Should().HaveCount(3).And.OnlyContain(n => n.DeduplicationKey!.StartsWith("booking:1:"));
        (await f.Db.EmailLogs.CountAsync()).Should().Be(2);
    }

    [Theory]
    [InlineData("CheckIn")]
    [InlineData("CheckOut")]
    public async Task Reminder_ProcessesBookingsBeyondFirstBatchEvenOnRepeatedScans(string type)
    {
        using var f = new Fixture();
        f.Db.Bookings.AddRange(Enumerable.Range(1, 55).Select(i => Booking(i, type)));
        await f.Db.SaveChangesAsync(); await f.Scan(type); await f.Scan(type);
        (await f.Db.EmailLogs.CountAsync()).Should().Be(110);
        (await f.Db.Notifications.CountAsync()).Should().Be(165);
        (await f.Db.Notifications.ToListAsync()).Should().Contain(n => n.DeduplicationKey!.StartsWith("booking:55:"));
    }

    [Theory]
    [InlineData(false, false, 0)]
    [InlineData(true, true, 1)]
    [InlineData(true, false, 2)]
    public async Task EmailHonorsGlobalSettingAndRecipientPreferenceWithoutRemovingAppReminder(bool enabled, bool optedOut, int count)
    {
        using var f = new Fixture(); f.Settings.EmailEnabled = enabled;
        if (optedOut) f.Db.NotificationPreferences.Add(new NotificationPreference { UserId = 10, EmailEnabled = false });
        f.Db.Bookings.Add(Booking(1, "CheckIn")); await f.Db.SaveChangesAsync(); await f.Scan("CheckIn");
        (await f.Db.Notifications.CountAsync()).Should().Be(3); (await f.Db.EmailLogs.CountAsync()).Should().Be(count);
        if (optedOut) (await f.Db.EmailLogs.ToListAsync()).Should().NotContain(e => e.RecipientEmail == "customer@example.invalid");
    }

    [Fact]
    public async Task RecipientWithoutEmailStillReceivesAppReminder()
    {
        using var f = new Fixture();
        (await f.Db.Users.SingleAsync(u => u.Id == 10)).Email = "";
        f.Db.Bookings.Add(Booking(1, "CheckIn")); await f.Db.SaveChangesAsync(); await f.Scan("CheckIn");
        (await f.Db.Notifications.CountAsync()).Should().Be(3);
        (await f.Db.EmailLogs.SingleAsync()).RecipientEmail.Should().Be("owner@example.invalid");
    }

    [Fact]
    public async Task ReminderHoursConfigurationControlsWhenEmailIsQueued()
    {
        using var f = new Fixture(); f.Settings.ReminderHours = 1;
        f.Db.Bookings.Add(Booking(1, "CheckOut", Now.AddMinutes(90))); await f.Db.SaveChangesAsync(); await f.Scan("CheckOut");
        (await f.Db.EmailLogs.CountAsync()).Should().Be(0);
        f.Settings.ReminderHours = 3; await f.Scan("CheckOut");
        (await f.Db.EmailLogs.CountAsync()).Should().Be(2);
    }

    private sealed class PassthroughEncryptionService : IEncryptionService
    {
        public string? Encrypt(string? plainText) => plainText;
        public string? Decrypt(string? cipherTextBase64) => cipherTextBase64;
    }
}
