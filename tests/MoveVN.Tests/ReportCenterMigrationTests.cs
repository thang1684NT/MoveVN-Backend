using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Infrastructure;
using Microsoft.EntityFrameworkCore.Migrations;
using Microsoft.EntityFrameworkCore.Migrations.Operations;
using MoveVN.Infrastructure.Persistence;
using MoveVN.Infrastructure.Persistence.Migrations;
using MoveVN.Infrastructure.Services.ReportCenter;
using Microsoft.Extensions.Logging.Abstractions;

namespace MoveVN.Tests;

public class ReportCenterMigrationTests
{
    [Fact]
    public void Migration_only_creates_report_tables_indexes_and_foreign_keys()
    {
        var migration = new AddReportCenter();
        Assert.Equal(["ReportTemplates", "ReportSchedules", "ReportExportJobs"], migration.UpOperations.OfType<CreateTableOperation>().Select(x => x.Name));
        Assert.All(migration.UpOperations, op => Assert.True(op is CreateTableOperation or CreateIndexOperation));
        Assert.Equal(3, migration.DownOperations.OfType<DropTableOperation>().Count());
        using var db = new DesignTimeDbContextFactory().CreateDbContext(["--offline"]);
        var commands = db.GetService<IMigrationsSqlGenerator>().Generate(migration.UpOperations, db.Model);
        Assert.All(commands, command => Assert.DoesNotContain("ALTER TABLE \"Bookings\"", command.CommandText));
        Assert.Contains(commands, command => command.CommandText.Contains("REFERENCES \"Users\""));
    }

    [ReportPostgresFact]
    public async Task Migration_applies_on_isolated_Postgres_and_preserves_existing_tables()
    {
        await using var f = new ReportCenterFixture(); await f.InitializeAsync();
        Assert.True(f.Db.Database.IsNpgsql());
        // This fixture has its own random schema inside a guarded local test database.
        await f.Db.Database.ExecuteSqlRawAsync("DROP TABLE \"ReportExportJobs\"; DROP TABLE \"ReportSchedules\"; DROP TABLE \"ReportTemplates\";");
        await using var transaction = await f.Db.Database.BeginTransactionAsync();
        foreach (var command in f.Db.GetService<IMigrationsSqlGenerator>().Generate(new AddReportCenter().UpOperations, f.Db.Model))
            await f.Db.Database.ExecuteSqlRawAsync(command.CommandText);
        await transaction.CommitAsync();
        Assert.Equal(2, await f.Db.Users.CountAsync());
        var job = await f.Service.CreateExportAsync(1, ReportCenterFixture.Request(), CancellationToken.None);
        await f.Processor.TickAsync(CancellationToken.None);
        Assert.Equal(new byte[] { 1, 2, 3 }, (await f.Service.DownloadAsync(1, job.Id, CancellationToken.None)).Content);
    }

    private sealed class ReportPostgresFact : FactAttribute
    {
        public ReportPostgresFact()
        {
            if (string.IsNullOrWhiteSpace(Environment.GetEnvironmentVariable("REPORT_CENTER_TEST_PG")))
                Skip = "Set REPORT_CENTER_TEST_PG to an isolated local PostgreSQL test database.";
        }
    }

    [ReportPostgresFact]
    public async Task Two_Postgres_workers_enqueue_one_occurrence_and_only_one_claims_export()
    {
        await using var f = new ReportCenterFixture(); await f.InitializeAsync();
        var template = await f.Service.SaveTemplateAsync(1, null, ReportCenterFixture.Request("previousWeek"), CancellationToken.None);
        await f.Service.SaveScheduleAsync(1, null, new() { Name = "Weekly", TemplateId = template.Id }, CancellationToken.None);
        f.Clock.UtcNow = f.Clock.UtcNow.AddDays(10);
        await using var firstDb = f.IndependentContext(); await using var secondDb = f.IndependentContext();
        var firstBuilder = new RecordingReportBuilder(); var secondBuilder = new RecordingReportBuilder();
        await Task.WhenAll(new ReportCenterProcessor(firstDb, firstBuilder, f.Clock, NullLogger<ReportCenterProcessor>.Instance).TickAsync(CancellationToken.None),
            new ReportCenterProcessor(secondDb, secondBuilder, f.Clock, NullLogger<ReportCenterProcessor>.Instance).TickAsync(CancellationToken.None));
        Assert.Single(await f.Db.ReportExportJobs.AsNoTracking().ToListAsync());
        Assert.Equal(1, firstBuilder.Calls + secondBuilder.Calls);
        Assert.Equal("Completed", (await f.Service.JobsAsync(1, new(), CancellationToken.None)).Items.Single().Status);
    }
}
