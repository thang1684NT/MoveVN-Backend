using FluentAssertions;
using Microsoft.Data.Sqlite;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging.Abstractions;
using Microsoft.Extensions.Configuration;
using Microsoft.EntityFrameworkCore.Infrastructure;
using Microsoft.EntityFrameworkCore.Migrations;
using MoveVN.Infrastructure.Persistence.Migrations;
using MoveVN.Api.Services;
using MoveVN.Application.Common;
using MoveVN.Application.Common.Interfaces;
using MoveVN.Application.Modules.Notifications.Interfaces;
using MoveVN.Domain.Entities;
using MoveVN.Infrastructure.Persistence;
using MoveVN.Infrastructure.Services;

namespace MoveVN.Tests;

public class EmailDeliveryStorageTests
{
    private sealed class DeliveryContext(DbContextOptions<AppDbContext> options) : AppDbContext(options)
    {
        protected override void OnModelCreating(ModelBuilder builder)
        {
            base.OnModelCreating(builder);
            var keep = new HashSet<Type> { typeof(EmailAccount), typeof(EmailLog), typeof(EmailRoutingRule), typeof(Notification) };
            foreach (var entity in builder.Model.GetEntityTypes().Where(entity => !keep.Contains(entity.ClrType)).ToList())
                builder.Ignore(entity.ClrType);
        }
    }

    private static async Task<ServiceProvider> Provider()
    {
        var services = new ServiceCollection();
        services.AddSingleton(_ => new SqliteConnection("Data Source=:memory:"));
        services.AddScoped<AppDbContext>(provider => new DeliveryContext(new DbContextOptionsBuilder<AppDbContext>()
            .UseSqlite(provider.GetRequiredService<SqliteConnection>()).Options));
        services.AddScoped<IEmailSender, QueuedEmailSender>();
        services.AddScoped<IEmailAccountResolver, EmailAccountResolver>();
        services.AddScoped(provider => new SmtpEmailSender(provider.GetRequiredService<IEncryptionService>(),
            new ConfigurationBuilder().Build(), NullLogger<SmtpEmailSender>.Instance, provider.GetRequiredService<AppDbContext>()));
        services.AddSingleton(DeliveryTestProxy.Create<IEncryptionService>((_, args) => args![0]));
        services.AddScoped(provider => DeliveryTestProxy.Create<INotificationEmailRecovery>((_, args) =>
            provider.GetRequiredService<IEmailSender>().SendNotificationOnceAsync((long)args![1]!, "test@example.invalid", "Test", "Title", "Body")));
        var result = services.BuildServiceProvider();
        await result.GetRequiredService<SqliteConnection>().OpenAsync();
        using var scope = result.CreateScope();
        await scope.ServiceProvider.GetRequiredService<AppDbContext>().Database.EnsureCreatedAsync();
        return result;
    }

    [Fact]
    public async Task Notification_email_enqueue_is_idempotent_across_scopes_and_has_a_unique_database_constraint()
    {
        await using var provider = await Provider();
        for (var i = 0; i < 2; i++)
        {
            using var scope = provider.CreateScope();
            await scope.ServiceProvider.GetRequiredService<IEmailSender>().SendNotificationOnceAsync(42, "a@example.invalid", "A", "Title", "Body");
        }
        using var verification = provider.CreateScope();
        var db = verification.ServiceProvider.GetRequiredService<AppDbContext>();
        (await db.EmailLogs.CountAsync()).Should().Be(1);
        db.EmailLogs.Add(new EmailLog { NotificationId = 42 });
        await ((Func<Task>)(async () => await db.SaveChangesAsync())).Should().ThrowAsync<DbUpdateException>();
    }

    [Fact]
    public async Task Recovery_enqueues_only_opted_in_notifications_and_clears_pending_state_after_success()
    {
        await using var provider = await Provider();
        using (var scope = provider.CreateScope())
        {
            var db = scope.ServiceProvider.GetRequiredService<AppDbContext>();
            db.Notifications.AddRange(new Notification { Id = 1, UserId = 10, Channel = "Both", EmailQueuePending = true },
                new Notification { Id = 2, UserId = 10, Channel = "Both", EmailQueuePending = false });
            await db.SaveChangesAsync();
        }
        var worker = new EmailDeliveryBackgroundService(provider.GetRequiredService<IServiceScopeFactory>(), NullLogger<EmailDeliveryBackgroundService>.Instance);
        await worker.RecoverPendingNotificationsAsync(default);
        await worker.RecoverPendingNotificationsAsync(default);
        using var check = provider.CreateScope();
        var database = check.ServiceProvider.GetRequiredService<AppDbContext>();
        (await database.EmailLogs.SingleAsync()).NotificationId.Should().Be(1);
        (await database.Notifications.AnyAsync(item => item.EmailQueuePending)).Should().BeFalse();
    }

    [Fact]
    public async Task Last_quota_slot_can_be_reserved_once_and_failed_send_can_release_it()
    {
        await using var provider = await Provider();
        using var scope = provider.CreateScope();
        var db = scope.ServiceProvider.GetRequiredService<AppDbContext>();
        var now = DateTime.UtcNow;
        db.EmailAccounts.Add(new EmailAccount { Id = 1, Code = "quota", IsActive = true, DailyQuota = 2, SentToday = 1, QuotaResetAt = EmailAccountQuota.NextResetAt(now) });
        await db.SaveChangesAsync();
        var reserved = await EmailQuotaReservations.TryReserveAsync(db, 1, now, default);
        reserved.Should().NotBeNull();
        (await EmailQuotaReservations.TryReserveAsync(db, 1, now, default)).Should().BeNull();
        await EmailQuotaReservations.ReleaseAsync(db, 1, reserved!.Value, default);
        (await EmailQuotaReservations.TryReserveAsync(db, 1, now, default)).Should().NotBeNull();
    }

    [Fact]
    public async Task Quota_resets_at_Vietnam_midnight_and_old_release_cannot_decrement_new_day()
    {
        await using var provider = await Provider();
        using var scope = provider.CreateScope();
        var db = scope.ServiceProvider.GetRequiredService<AppDbContext>();
        var now = new DateTime(2026, 11, 30, 17, 0, 0, DateTimeKind.Utc);
        db.EmailAccounts.Add(new EmailAccount { Id = 1, Code = "quota", IsActive = true, DailyQuota = 1, SentToday = 1, QuotaResetAt = now });
        await db.SaveChangesAsync();
        var window = await EmailQuotaReservations.TryReserveAsync(db, 1, now, default);
        window.Should().Be(EmailAccountQuota.NextResetAt(now));
        await EmailQuotaReservations.ReleaseAsync(db, 1, now, default);
        (await db.EmailAccounts.AsNoTracking().SingleAsync()).SentToday.Should().Be(1);
        await db.EmailAccounts.ExecuteUpdateAsync(update => update.SetProperty(item => item.IsActive, false));
        (await EmailQuotaReservations.TryReserveAsync(db, 1, now.AddDays(1), default)).Should().BeNull();
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public async Task Worker_defers_exhausted_quota_without_dropping_payload_or_consuming_an_attempt(bool selectedSender)
    {
        await using var provider = await Provider();
        using (var scope = provider.CreateScope())
        {
            var db = scope.ServiceProvider.GetRequiredService<AppDbContext>();
            db.EmailAccounts.Add(new EmailAccount { Id = 1, Code = "full", IsActive = true, DailyQuota = 1, SentToday = 1, QuotaResetAt = EmailAccountQuota.NextResetAt(DateTime.UtcNow) });
            db.EmailLogs.Add(new EmailLog { Id = 1, EmailAccountId = selectedSender ? 1 : null, Status = "Processing", PayloadJson = "Preserve me", AttemptCount = 0 });
            await db.SaveChangesAsync();
        }
        var worker = new EmailDeliveryBackgroundService(provider.GetRequiredService<IServiceScopeFactory>(), NullLogger<EmailDeliveryBackgroundService>.Instance);
        await worker.DeliverAsync(1, default);
        using var verification = provider.CreateScope();
        var email = await verification.ServiceProvider.GetRequiredService<AppDbContext>().EmailLogs.SingleAsync();
        email.Status.Should().Be("Retry");
        email.AttemptCount.Should().Be(0);
        email.PayloadJson.Should().Be("Preserve me");
        email.NextAttemptAt.Should().Be(EmailAccountQuota.NextResetAt(DateTime.UtcNow));
    }

    [Fact]
    public async Task Migration_preserves_old_rows_and_does_not_opt_them_into_email_recovery()
    {
        await using var connection = new SqliteConnection("Data Source=:memory:");
        await connection.OpenAsync();
        await using var db = new DeliveryContext(new DbContextOptionsBuilder<AppDbContext>().UseSqlite(connection).Options);
        await db.Database.ExecuteSqlRawAsync("CREATE TABLE Notifications (id INTEGER PRIMARY KEY); INSERT INTO Notifications (id) VALUES (1); CREATE TABLE EmailLogs (id INTEGER PRIMARY KEY); INSERT INTO EmailLogs (id) VALUES (1);");
        var commands = db.GetService<IMigrationsSqlGenerator>().Generate(new AddNotificationEmailRecovery().UpOperations, db.Model);
        foreach (var command in commands) await db.Database.ExecuteSqlRawAsync(command.CommandText);
        (await db.Database.SqlQueryRaw<bool>("SELECT email_queue_pending AS Value FROM Notifications WHERE id = 1").SingleAsync()).Should().BeFalse();
        (await db.Database.SqlQueryRaw<long?>("SELECT notification_id AS Value FROM EmailLogs WHERE id = 1").SingleAsync()).Should().BeNull();
    }
}
