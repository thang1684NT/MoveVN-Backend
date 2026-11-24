using System.Text.RegularExpressions;
using System.Data.Common;
using Microsoft.Data.Sqlite;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Logging.Abstractions;
using MoveVN.Application.Modules.ReportCenter;
using MoveVN.Application.Modules.Reporting.DTOs;
using MoveVN.Domain.Entities;
using MoveVN.Infrastructure.Persistence;
using MoveVN.Infrastructure.Services.ReportCenter;
using Npgsql;

namespace MoveVN.Tests;

internal sealed class ReportTestClock : TimeProvider
{
    public DateTime UtcNow { get; set; } = new(2026, 10, 8, 2, 0, 0, DateTimeKind.Utc);
    public override DateTimeOffset GetUtcNow() => new(UtcNow);
}

internal sealed class ReportCenterFixture : IAsyncDisposable
{
    private readonly DbConnection connection;
    private readonly string? schema;
    private readonly string? independentConnection;
    public ReportCenterFixture()
    {
        var postgres = Environment.GetEnvironmentVariable("REPORT_CENTER_TEST_PG");
        if (string.IsNullOrWhiteSpace(postgres)) { connection = new SqliteConnection("Data Source=:memory:"); return; }
        var settings = new NpgsqlConnectionStringBuilder(postgres);
        if (settings.Host != "127.0.0.1" || !settings.Database!.StartsWith("movevn_report_test_", StringComparison.Ordinal))
            throw new InvalidOperationException("Report tests require an isolated local movevn_report_test_* database.");
        schema = "test_" + Guid.NewGuid().ToString("N");
        settings.SearchPath = schema;
        independentConnection = settings.ConnectionString;
        connection = new NpgsqlConnection(independentConnection);
    }
    public AppDbContext Db { get; private set; } = null!;
    public ReportTestClock Clock { get; } = new();
    public ReportCenterService Service => new(Db, Clock);
    public RecordingReportBuilder Builder { get; } = new();
    public AppDbContext IndependentContext() => connection is NpgsqlConnection
        ? new ReportOnlyContext(new DbContextOptionsBuilder<AppDbContext>().UseNpgsql(independentConnection).Options)
        : throw new InvalidOperationException("Independent workers require PostgreSQL.");
    public ReportCenterProcessor Processor => new(Db, Builder, Clock, NullLogger<ReportCenterProcessor>.Instance);
    public async Task InitializeAsync()
    {
        await connection.OpenAsync();
        var options = new DbContextOptionsBuilder<AppDbContext>();
        if (connection is NpgsqlConnection) options.UseNpgsql(connection); else options.UseSqlite(connection);
        Db = new ReportOnlyContext(options.Options);
        // schema is a generated GUID identifier; it never contains user input.
        if (schema is not null) await Db.Database.ExecuteSqlRawAsync("CREATE SCHEMA \"" + schema + "\"");
        await Db.Database.ExecuteSqlRawAsync(Db.Database.GenerateCreateScript());
        Db.Users.AddRange(new User { Id = 1, Status = "Active", FullName = "Admin" }, new User { Id = 2, Status = "Active", FullName = "Staff" });
        Db.Roles.AddRange(new Role { Id = 1, Name = "Admin" }, new Role { Id = 2, Name = "Staff" });
        Db.UserRoles.AddRange(new UserRole { Id = 1, UserId = 1, RoleId = 1 }, new UserRole { Id = 2, UserId = 2, RoleId = 2 });
        await Db.SaveChangesAsync();
        Db.ChangeTracker.Clear();
    }
    public static CreateReportExportRequest Request(string range = "last7days") => new() { Name = "Test report", Definition = new() { Kind = "bookings", RangeMode = range } };
    public async ValueTask DisposeAsync() { if (Db is not null) await Db.DisposeAsync(); await connection.DisposeAsync(); }

    // Exercise relational transactions, constraints and ExecuteUpdate using only this module's tables.
    // The production application's unrelated PostgreSQL-specific entities are deliberately excluded.
    private sealed class ReportOnlyContext(DbContextOptions<AppDbContext> options) : AppDbContext(options)
    {
        protected override void OnModelCreating(ModelBuilder builder)
        {
            Type[] allowed = [typeof(User), typeof(Role), typeof(UserRole), typeof(ReportTemplate), typeof(ReportSchedule), typeof(ReportExportJob)];
            foreach (var entity in builder.Model.GetEntityTypes().ToArray())
                if (!allowed.Contains(entity.ClrType)) builder.Ignore(entity.ClrType);
            builder.Entity<User>().ToTable("Users");
            builder.Entity<Role>().ToTable("Roles");
            builder.Entity<UserRole>().ToTable("UserRoles");
            ReportCenterEntityConfiguration.Configure(builder);
            foreach (var entity in builder.Model.GetEntityTypes())
                foreach (var property in entity.GetProperties())
                    property.SetColumnName(Regex.Replace(property.Name, "(?<!^)([A-Z])", "_$1").ToLowerInvariant());
        }
    }
}

internal sealed class RecordingReportBuilder : IReportWorkbookBuilder
{
    public Func<Task>? DuringBuild { get; set; }
    public Exception? Failure { get; set; }
    public int Calls { get; private set; }
    public ReportPeriod? Period { get; private set; }
    public async Task<ReportFile> BuildAsync(ReportDefinition definition, ReportPeriod period, string name, DateTime generatedAt, CancellationToken ct)
    {
        Calls++; Period = period;
        if (DuringBuild is not null) await DuringBuild();
        if (Failure is not null) throw Failure;
        return new([1, 2, 3], "test.xlsx", 61);
    }
}
