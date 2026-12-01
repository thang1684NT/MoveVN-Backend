using Microsoft.EntityFrameworkCore;
using MoveVN.Application.Modules.ReportCenter;
using MoveVN.Domain.Entities;
using MoveVN.Infrastructure.Services.ReportCenter;

namespace MoveVN.Tests;

public class ReportCenterTests
{
    private static readonly CancellationToken Ct = CancellationToken.None;

    [Fact]
    public async Task VehicleScopeSurvivesTemplateAndExportSerialization()
    {
        await using var f = new ReportCenterFixture(); await f.InitializeAsync();
        var request = ReportCenterFixture.Request();
        request.Definition.Kind = "vehicles"; request.Definition.VehicleType = "Car";
        request.Definition.BrandId = 1; request.Definition.ModelId = 2; request.Definition.City = "Hà Nội";
        var template = await f.Service.SaveTemplateAsync(1, null, request, Ct);
        Assert.Equal("Car", template.Definition.VehicleType); Assert.Equal(1, template.Definition.BrandId);
        Assert.Equal(2, template.Definition.ModelId); Assert.Equal("Hà Nội", template.Definition.City);
        var job = await f.Service.CreateExportAsync(1, request, Ct);
        Assert.Equal("Hà Nội", job.Definition.City); Assert.Equal(2, job.Definition.ModelId);
    }

    [Theory]
    [InlineData("bookings", "Car", null, null, null)]
    [InlineData("users", null, 1, null, null)]
    [InlineData("overview", null, null, 1, null)]
    [InlineData("operations", null, null, null, "Hà Nội")]
    [InlineData("vehicles", "Truck", null, null, null)]
    [InlineData("vehicles", null, -1, null, null)]
    public void InvalidVehicleExportScopeIsRejected(string kind, string? type, int? brandId, int? modelId, string? city)
    {
        var definition = new ReportDefinition { Kind = kind, VehicleType = type, BrandId = brandId, ModelId = modelId, City = city };
        Assert.Throws<ReportCenterException>(() => ReportCenterRules.Validate(definition, new(2026, 10, 8)));
    }

    [Theory]
    [InlineData("2026-10-04T17:30:00Z", "previousWeek", "2026-09-28", "2026-10-04")]
    [InlineData("2024-03-01T00:00:00Z", "previousMonth", "2024-02-01", "2024-02-29")]
    [InlineData("2026-10-07T17:01:00Z", "last7days", "2026-10-02", "2026-10-08")]
    public void Periods_use_Vietnam_day_and_calendar_boundaries(string now, string range, string from, string to)
    {
        var period = ReportCenterRules.Validate(ReportCenterFixture.Request(range).Definition, DateTime.Parse(now).ToUniversalTime());
        Assert.Equal(DateOnly.Parse(from), period.FromDate); Assert.Equal(DateOnly.Parse(to), period.ToDate);
    }

    [Theory]
    [InlineData("weekly", 1, 8, "2026-10-05T01:00:00Z", "2026-10-12T01:00:00Z")]
    [InlineData("weekly", 7, 0, "2026-10-03T16:59:00Z", "2026-10-03T17:00:00Z")]
    [InlineData("monthly", 28, 8, "2026-02-28T01:00:00Z", "2026-03-28T01:00:00Z")]
    public void Next_run_is_strictly_future_in_Vietnam(string frequency, int day, int hour, string after, string expected)
        => Assert.Equal(DateTime.Parse(expected).ToUniversalTime(), ReportCenterRules.NextRun(frequency, day, hour, DateTime.Parse(after).ToUniversalTime()));

    [Theory]
    [InlineData("weekly", 0, 8)] [InlineData("weekly", 8, 8)] [InlineData("monthly", 29, 8)]
    [InlineData("monthly", 28, 24)] [InlineData("daily", 1, 8)]
    public void Invalid_schedules_are_rejected(string frequency, int day, int hour)
        => Assert.Equal(400, Assert.Throws<ReportCenterException>(() => ReportCenterRules.NextRun(frequency, day, hour, DateTime.UtcNow)).StatusCode);

    [Fact]
    public void Definition_rejects_foreign_columns_filters_and_fixed_schedule()
    {
        var d = new ReportDefinition { Kind = "users", Status = "Completed" };
        Assert.Throws<ReportCenterException>(() => ReportCenterRules.Validate(d, DateTime.UtcNow));
        d.Kind = "bookings"; d.Status = " ";
        Assert.Throws<ReportCenterException>(() => ReportCenterRules.Validate(d, DateTime.UtcNow));
        d.Kind = "users";
        d.Status = null; d.Columns = ["passwordHash"];
        Assert.Throws<ReportCenterException>(() => ReportCenterRules.Validate(d, DateTime.UtcNow));
        d.Columns = ["fullName", "fullName"];
        Assert.Throws<ReportCenterException>(() => ReportCenterRules.Validate(d, DateTime.UtcNow));
        d.Columns = []; d.RangeMode = "custom";
        Assert.Throws<ReportCenterException>(() => ReportCenterRules.Validate(d, DateTime.UtcNow, true));
    }

    [Fact]
    public async Task Templates_schedules_jobs_and_files_are_private_to_creator()
    {
        await using var f = new ReportCenterFixture(); await f.InitializeAsync();
        var template = await f.Service.SaveTemplateAsync(1, null, ReportCenterFixture.Request(), Ct);
        var job = await f.Service.CreateExportAsync(1, ReportCenterFixture.Request(), Ct);
        Assert.Empty(await f.Service.TemplatesAsync(2, Ct)); Assert.Empty((await f.Service.JobsAsync(2, new(), Ct)).Items);
        Assert.Equal(404, (await Assert.ThrowsAsync<ReportCenterException>(() => f.Service.DeleteTemplateAsync(2, template.Id, Ct))).StatusCode);
        Assert.Equal(404, (await Assert.ThrowsAsync<ReportCenterException>(() => f.Service.DownloadAsync(2, job.Id, Ct))).StatusCode);
        Assert.Equal(404, (await Assert.ThrowsAsync<ReportCenterException>(() => f.Service.CancelAsync(2, job.Id, Ct))).StatusCode);
        Assert.Equal(404, (await Assert.ThrowsAsync<ReportCenterException>(() => f.Service.SaveScheduleAsync(2, null, new() { Name = "foreign", TemplateId = template.Id }, Ct))).StatusCode);
    }

    [Fact]
    public async Task Export_freezes_period_and_history_omits_file_payload()
    {
        await using var f = new ReportCenterFixture(); await f.InitializeAsync();
        var job = await f.Service.CreateExportAsync(1, ReportCenterFixture.Request(), Ct);
        f.Clock.UtcNow = f.Clock.UtcNow.AddDays(1);
        await f.Processor.TickAsync(Ct);
        Assert.Equal(new DateOnly(2026, 10, 8), f.Builder.Period!.ToDate);
        var history = await f.Service.JobsAsync(1, new(), Ct);
        Assert.True(history.Items.Single().CanDownload); Assert.Equal(61, history.Items.Single().RowCount);
        Assert.DoesNotContain("file_content", f.Db.ReportExportJobs.Select(ReportCenterService.JobMetadata).ToQueryString());
        Assert.Equal(new byte[] { 1, 2, 3 }, (await f.Service.DownloadAsync(1, job.Id, Ct)).Content);
        f.Clock.UtcNow = f.Clock.UtcNow.AddDays(14);
        await f.Processor.TickAsync(Ct);
        Assert.Null((await f.Db.ReportExportJobs.AsNoTracking().SingleAsync()).FileContent);
        Assert.False((await f.Service.JobsAsync(1, new(), Ct)).Items.Single().CanDownload);
        Assert.Equal(410, (await Assert.ThrowsAsync<ReportCenterException>(() => f.Service.DownloadAsync(1, job.Id, Ct))).StatusCode);
    }

    [Fact]
    public async Task Cancelled_or_reclaimed_job_cannot_be_overwritten_by_old_worker()
    {
        await using var f = new ReportCenterFixture(); await f.InitializeAsync();
        var job = await f.Service.CreateExportAsync(1, ReportCenterFixture.Request(), Ct);
        f.Builder.DuringBuild = () => f.Service.CancelAsync(1, job.Id, Ct);
        await f.Processor.TickAsync(Ct);
        var row = await f.Db.ReportExportJobs.AsNoTracking().SingleAsync();
        Assert.Equal("Cancelled", row.Status); Assert.Null(row.FileContent);
        Assert.Equal(409, (await Assert.ThrowsAsync<ReportCenterException>(() => f.Service.RetryAsync(1, job.Id, Ct))).StatusCode);
        var next = await f.Service.CreateExportAsync(1, ReportCenterFixture.Request(), Ct);
        var newLease = Guid.NewGuid();
        f.Builder.DuringBuild = async () => { await f.Db.ReportExportJobs.Where(x => x.Id == next.Id).ExecuteUpdateAsync(s => s.SetProperty(x => x.LeaseToken, newLease)); };
        await f.Processor.TickAsync(Ct);
        row = await f.Db.ReportExportJobs.AsNoTracking().SingleAsync(x => x.Id == next.Id);
        Assert.Equal("Processing", row.Status); Assert.Equal(newLease, row.LeaseToken); Assert.Null(row.FileContent);
    }

    [Fact]
    public async Task Failures_hide_internal_details_and_retry_requires_owner_and_capacity()
    {
        await using var f = new ReportCenterFixture(); await f.InitializeAsync();
        var job = await f.Service.CreateExportAsync(1, ReportCenterFixture.Request(), Ct);
        f.Builder.Failure = new InvalidOperationException("secret connection information");
        await f.Processor.TickAsync(Ct);
        var failed = (await f.Service.JobsAsync(1, new() { Status = "Failed" }, Ct)).Items.Single();
        Assert.DoesNotContain("secret", failed.Error); Assert.Equal("Failed", failed.Status);
        for (var i = 0; i < 10; i++) await f.Service.CreateExportAsync(1, ReportCenterFixture.Request(), Ct);
        Assert.Equal(409, (await Assert.ThrowsAsync<ReportCenterException>(() => f.Service.RetryAsync(1, job.Id, Ct))).StatusCode);
        Assert.Equal(409, (await Assert.ThrowsAsync<ReportCenterException>(() => f.Service.CreateExportAsync(1, ReportCenterFixture.Request(), Ct))).StatusCode);
        var other = (await f.Service.JobsAsync(1, new() { Status = "Pending" }, Ct)).Items.First();
        await f.Service.CancelAsync(1, other.Id, Ct);
        Assert.Equal("Pending", (await f.Service.RetryAsync(1, job.Id, Ct)).Status);
    }

    [Fact]
    public async Task Interrupted_third_attempt_is_failed_instead_of_stuck_forever()
    {
        await using var f = new ReportCenterFixture(); await f.InitializeAsync();
        var job = await f.Service.CreateExportAsync(1, ReportCenterFixture.Request(), Ct);
        await f.Db.ReportExportJobs.Where(x => x.Id == job.Id).ExecuteUpdateAsync(s => s.SetProperty(x => x.Status, "Processing")
            .SetProperty(x => x.Attempts, 3).SetProperty(x => x.LeaseUntil, f.Clock.UtcNow.AddMinutes(-1)));
        await f.Processor.TickAsync(Ct);
        Assert.Equal("Failed", (await f.Service.JobsAsync(1, new(), Ct)).Items.Single().Status); Assert.Equal(0, f.Builder.Calls);
    }

    [Fact]
    public async Task Due_schedule_is_enqueued_once_and_catches_up_only_latest_occurrence()
    {
        await using var f = new ReportCenterFixture(); await f.InitializeAsync();
        var template = await f.Service.SaveTemplateAsync(1, null, ReportCenterFixture.Request("previousWeek"), Ct);
        var schedule = await f.Service.SaveScheduleAsync(1, null, new() { Name = "Weekly", TemplateId = template.Id, Frequency = "weekly", Day = 1, Hour = 8 }, Ct);
        Assert.Equal(409, (await Assert.ThrowsAsync<ReportCenterException>(() => f.Service.DeleteTemplateAsync(1, template.Id, Ct))).StatusCode);
        f.Clock.UtcNow = new(2026, 11, 4, 2, 0, 0, DateTimeKind.Utc);
        await f.Processor.TickAsync(Ct); await f.Processor.TickAsync(Ct);
        var job = await f.Db.ReportExportJobs.AsNoTracking().SingleAsync();
        Assert.Equal(schedule.Id, job.ScheduleId); Assert.Equal(new DateOnly(2026, 10, 26), job.FromDate); Assert.Equal(new DateOnly(2026, 11, 1), job.ToDate);
        Assert.Equal("Completed", job.Status); Assert.Equal(1, f.Builder.Calls);
        await f.Service.DeleteScheduleAsync(1, schedule.Id, Ct);
        Assert.Null((await f.Db.ReportExportJobs.AsNoTracking().SingleAsync()).ScheduleId);
        await f.Service.DeleteTemplateAsync(1, template.Id, Ct);
        Assert.Single((await f.Service.JobsAsync(1, new(), Ct)).Items);
    }

    [Fact]
    public async Task Revoked_role_prevents_generation_and_disables_automatic_schedule()
    {
        await using var f = new ReportCenterFixture(); await f.InitializeAsync();
        var template = await f.Service.SaveTemplateAsync(1, null, ReportCenterFixture.Request(), Ct);
        await f.Service.SaveScheduleAsync(1, null, new() { Name = "Weekly", TemplateId = template.Id }, Ct);
        await f.Service.CreateExportAsync(1, ReportCenterFixture.Request(), Ct);
        await f.Db.UserRoles.Where(x => x.UserId == 1).ExecuteDeleteAsync();
        f.Clock.UtcNow = f.Clock.UtcNow.AddDays(10);
        await f.Processor.TickAsync(Ct);
        Assert.False((await f.Service.SchedulesAsync(1, Ct)).Single().Enabled);
        Assert.Equal("Failed", (await f.Service.JobsAsync(1, new(), Ct)).Items.Single().Status); Assert.Equal(0, f.Builder.Calls);
    }
}
