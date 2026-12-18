using System.Data.Common;
using System.Text.RegularExpressions;
using Microsoft.Data.Sqlite;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Logging.Abstractions;
using MoveVN.Application.Common.Interfaces;
using MoveVN.Application.Common.Models;
using MoveVN.Application.Modules.Notifications.DTOs;
using MoveVN.Application.Modules.Notifications.Interfaces;
using MoveVN.Application.Modules.SupportTickets.Services;
using MoveVN.Domain.Entities;
using MoveVN.Infrastructure.Persistence;
using MoveVN.Infrastructure.Persistence.Repositories.SupportTickets;
using MoveVN.Infrastructure.Services.SupportQuality;
using Npgsql;

namespace MoveVN.Tests;

internal sealed class SupportQualityFixture : IAsyncDisposable
{
    private readonly DbConnection connection;
    private readonly string? schema;
    private readonly string? independentConnection;
    public SupportQualityFixture()
    {
        var pg = Environment.GetEnvironmentVariable("SUPPORT_QUALITY_TEST_PG");
        if (string.IsNullOrWhiteSpace(pg)) { connection = new SqliteConnection("Data Source=:memory:"); return; }
        var options = new NpgsqlConnectionStringBuilder(pg);
        if (options.Host != "127.0.0.1" || !options.Database!.StartsWith("movevn_support_test_", StringComparison.Ordinal))
            throw new InvalidOperationException("Support quality tests only accept an isolated local movevn_support_test_* database.");
        schema = "test_" + Guid.NewGuid().ToString("N"); options.SearchPath = schema;
        independentConnection = options.ConnectionString;
        connection = new NpgsqlConnection(independentConnection);
    }
    public AppDbContext Db { get; private set; } = null!;
    public ReportTestClock Clock { get; } = new() { UtcNow = new(2026, 10, 9, 3, 0, 0, DateTimeKind.Utc) };
    public RecordingSupportNotifications Notifications { get; } = new();
    public SupportQualityTracker Tracker => new(Db, Clock);
    public SupportQualityService Service => new(Db, Tracker, Clock);
    public SupportQualityProcessor Processor => new(Db, Tracker, Notifications, Clock, NullLogger<SupportQualityProcessor>.Instance);
    public SupportTicketService Tickets => new(new SupportTicketRepository(Db), Notifications, new UnusedCloudinary(), quality: Tracker, timeProvider: Clock);
    public AppDbContext IndependentContext() => new QualityContext(new DbContextOptionsBuilder<AppDbContext>().UseNpgsql(independentConnection).Options);
    public async Task InitializeAsync()
    {
        await connection.OpenAsync();
        if (schema is not null) { using var command = connection.CreateCommand(); command.CommandText = "CREATE SCHEMA \"" + schema + "\""; await command.ExecuteNonQueryAsync(); }
        var options = new DbContextOptionsBuilder<AppDbContext>();
        if (connection is NpgsqlConnection) options.UseNpgsql(connection); else options.UseSqlite(connection);
        Db = new QualityContext(options.Options);
        await Db.Database.ExecuteSqlRawAsync(Db.Database.GenerateCreateScript());
        Db.Users.AddRange(new User { Id = 1, FullName = "Admin", Status = "Active" }, new User { Id = 2, FullName = "Staff A", Status = "Active" },
            new User { Id = 3, FullName = "Staff B", Status = "Active" }, new User { Id = 4, FullName = "Customer", Status = "Active" }, new User { Id = 5, FullName = "Other customer", Status = "Active" });
        Db.Roles.AddRange(new Role { Id = 1, Name = "Admin" }, new Role { Id = 2, Name = "Staff" }, new Role { Id = 3, Name = "Customer" });
        Db.UserRoles.AddRange(new UserRole { Id = 1, UserId = 1, RoleId = 1 }, new UserRole { Id = 2, UserId = 2, RoleId = 2 }, new UserRole { Id = 3, UserId = 3, RoleId = 2 }, new UserRole { Id = 4, UserId = 4, RoleId = 3 }, new UserRole { Id = 5, UserId = 5, RoleId = 3 });
        foreach (var priority in MoveVN.Application.Modules.SupportQuality.SupportQualityRules.Priorities)
            Db.SupportSlaPolicies.Add(new() { Priority = priority, ResponseMinutes = 60, ResolutionMinutes = 120, WarningMinutes = 15,
                ActivatedAt = Clock.UtcNow.AddDays(-1), UpdatedAt = Clock.UtcNow, Version = Guid.NewGuid() });
        await Db.SaveChangesAsync(); Db.ChangeTracker.Clear();
    }
    public async Task<SupportTicket> AddTicketAsync(bool tracked = true, long? staff = 2, DateTime? created = null)
    {
        var ticket = new SupportTicket { UserId = 4, AssignedStaffId = staff, Subject = "Test request", Category = "Booking", Priority = "Normal",
            CreatedAt = created ?? Clock.UtcNow, TicketNumber = "TK" + Guid.NewGuid().ToString("N") };
        Db.SupportTickets.Add(ticket); await Db.SaveChangesAsync();
        if (tracked) { await Tracker.CreatedAsync(ticket, default); await Db.SaveChangesAsync(); }
        Db.ChangeTracker.Clear(); return ticket;
    }
    public async ValueTask DisposeAsync()
    {
        if (Db is not null) await Db.DisposeAsync();
        if (schema is not null && connection.State == System.Data.ConnectionState.Open)
        { using var command = connection.CreateCommand(); command.CommandText = "DROP SCHEMA \"" + schema + "\" CASCADE"; await command.ExecuteNonQueryAsync(); }
        await connection.DisposeAsync();
    }
    private sealed class QualityContext(DbContextOptions<AppDbContext> options) : AppDbContext(options)
    {
        protected override void OnModelCreating(ModelBuilder builder)
        {
            Type[] allowed = [typeof(User), typeof(Role), typeof(UserRole), typeof(SupportTicket), typeof(TicketMessage),
                typeof(SupportSlaPolicy), typeof(SupportSlaCycle), typeof(SupportTicketFeedback), typeof(SupportSlaReminder)];
            foreach (var entity in builder.Model.GetEntityTypes().ToArray()) if (!allowed.Contains(entity.ClrType)) builder.Ignore(entity.ClrType);
            builder.Entity<User>().ToTable("Users"); builder.Entity<Role>().ToTable("Roles"); builder.Entity<UserRole>().ToTable("UserRoles");
            builder.Entity<SupportTicket>().ToTable("SupportTickets"); builder.Entity<TicketMessage>().ToTable("TicketMessages");
            SupportQualityEntityConfiguration.Configure(builder);
            foreach (var entity in builder.Model.GetEntityTypes()) foreach (var property in entity.GetProperties())
                property.SetColumnName(Regex.Replace(property.Name, "(?<!^)([A-Z])", "_$1").ToLowerInvariant());
        }
    }
    private sealed class UnusedCloudinary : ICloudinaryService
    {
        public Task<CloudinaryUploadResult> UploadAsync(Stream stream, string name, string folder, CancellationToken ct = default) => throw new NotSupportedException();
        public Task<CloudinaryUploadResult> UploadWithPublicIdAsync(Stream stream, string name, string id, CancellationToken ct = default) => throw new NotSupportedException();
        public Task<string> GetSignedUrlAsync(string id, int expiryMinutes = 60) => throw new NotSupportedException();
        public Task DeleteAsync(string id, CancellationToken ct = default) => throw new NotSupportedException();
    }
}
internal sealed class RecordingSupportNotifications : INotificationService
{
    public List<CreateNotificationRequest> Requests { get; } = [];
    public bool Fail { get; set; }
    public Task<NotificationResponse> CreateAsync(CreateNotificationRequest request, CancellationToken ct = default)
    {
        if (Fail) throw new InvalidOperationException("Transient delivery failure");
        if (request.DeduplicationKey is null || !Requests.Any(x => x.UserId == request.UserId && x.DeduplicationKey == request.DeduplicationKey)) Requests.Add(request);
        return Task.FromResult(new NotificationResponse());
    }
    public Task<PagedResult<NotificationResponse>> GetMineAsync(bool? unreadOnly, int page, int pageSize, CancellationToken ct = default, string? lang = null, string? category = null) => throw new NotSupportedException();
    public Task<NotificationUnreadCountResponse> GetUnreadCountAsync(CancellationToken ct = default) => throw new NotSupportedException();
    public Task<NotificationResponse> MarkAsReadAsync(long id, CancellationToken ct = default, string? lang = null) => throw new NotSupportedException();
    public Task<MarkAllNotificationsReadResponse> MarkAllAsReadAsync(CancellationToken ct = default) => throw new NotSupportedException();
    public Task<BroadcastNotificationResponse> BroadcastAsync(BroadcastNotificationRequest request, CancellationToken ct = default) => throw new NotSupportedException();
}
