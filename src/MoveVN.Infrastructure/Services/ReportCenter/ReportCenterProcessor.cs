using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Logging;
using MoveVN.Application.Modules.ReportCenter;
using MoveVN.Application.Modules.Reporting.DTOs;
using MoveVN.Domain.Entities;
using MoveVN.Infrastructure.Persistence;

namespace MoveVN.Infrastructure.Services.ReportCenter;

public sealed class ReportCenterProcessor(AppDbContext db, IReportWorkbookBuilder workbook, TimeProvider clock,
    ILogger<ReportCenterProcessor> logger) : IReportCenterProcessor
{
    private DateTime Now => clock.GetUtcNow().UtcDateTime;

    public async Task TickAsync(CancellationToken ct)
    {
        var now = Now;
        await db.ReportExportJobs.Where(x => x.ExpiresAt <= now && x.FileContent != null)
            .ExecuteUpdateAsync(s => s.SetProperty(x => x.FileContent, (byte[]?)null), ct);
        await EnqueueSchedulesAsync(now, ct);
        // A process killed after claiming its third lease must not leave a permanent "Processing" row.
        await db.ReportExportJobs.Where(x => x.Status == "Processing" && x.LeaseUntil <= now && x.Attempts >= 3)
            .ExecuteUpdateAsync(s => s.SetProperty(x => x.Status, "Failed").SetProperty(x => x.CompletedAt, now)
                .SetProperty(x => x.LeaseToken, (Guid?)null).SetProperty(x => x.Error, "Xử lý bị gián đoạn nhiều lần. Vui lòng thử lại."), ct);
        var ids = await db.ReportExportJobs.AsNoTracking()
            .Where(x => x.Status == "Pending" || x.Status == "Processing" && x.LeaseUntil <= now && x.Attempts < 3)
            .OrderBy(x => x.CreatedAt).ThenBy(x => x.Id).Select(x => x.Id).Take(3).ToListAsync(ct);
        foreach (var id in ids) await ProcessAsync(id, ct);
    }

    private async Task<bool> CanGenerateAsync(long userId, CancellationToken ct)
        => await (from u in db.Users.AsNoTracking() join ur in db.UserRoles.AsNoTracking() on u.Id equals ur.UserId
                  join r in db.Roles.AsNoTracking() on ur.RoleId equals r.Id
                  where u.Id == userId && u.Status == "Active" && (r.Name == "Admin" || r.Name == "Staff")
                  select u.Id).AnyAsync(ct);

    private async Task EnqueueSchedulesAsync(DateTime now, CancellationToken ct)
    {
        var due = await (from s in db.ReportSchedules.AsNoTracking()
                         join t in db.ReportTemplates.AsNoTracking() on s.TemplateId equals t.Id
                         where s.Enabled && s.NextRunAt <= now
                         orderby s.NextRunAt, s.Id
                         select new { Schedule = s, Definition = t.DefinitionJson }).Take(100).ToListAsync(ct);
        foreach (var item in due)
        {
            var schedule = item.Schedule;
            if (!await CanGenerateAsync(schedule.CreatedBy, ct))
            {
                await db.ReportSchedules.Where(x => x.Id == schedule.Id && x.Enabled)
                    .ExecuteUpdateAsync(s => s.SetProperty(x => x.Enabled, false).SetProperty(x => x.UpdatedAt, now), ct);
                continue;
            }
            var next = ReportCenterRules.NextRun(schedule.Frequency, schedule.Day, schedule.Hour, now);
            // After downtime, create only the most recent due occurrence, not a burst of old reports.
            var occurrence = schedule.Frequency == "weekly" ? next.AddDays(-7) : next.AddMonths(-1);
            var definition = ReportCenterService.Deserialize(item.Definition);
            var period = ReportCenterRules.Validate(definition, occurrence, scheduled: true);
            await using var transaction = await db.Database.BeginTransactionAsync(ct);
            var claimed = await db.ReportSchedules.Where(x => x.Id == schedule.Id && x.Enabled && x.NextRunAt == schedule.NextRunAt)
                .ExecuteUpdateAsync(s => s.SetProperty(x => x.NextRunAt, next).SetProperty(x => x.LastRunAt, now)
                    .SetProperty(x => x.UpdatedAt, now), ct);
            if (claimed == 0) { await transaction.RollbackAsync(ct); continue; }
            var job = ReportCenterService.NewJob(schedule.CreatedBy, schedule.Name, definition, period.FromDate, period.ToDate, now);
            job.ScheduleId = schedule.Id; job.ScheduledFor = occurrence;
            db.ReportExportJobs.Add(job);
            await db.SaveChangesAsync(ct);
            await transaction.CommitAsync(ct);
            db.Entry(job).State = EntityState.Detached;
        }
    }

    private async Task ProcessAsync(Guid id, CancellationToken stoppingToken)
    {
        var now = Now;
        var lease = Guid.NewGuid();
        var claimed = await db.ReportExportJobs.Where(x => x.Id == id
                && (x.Status == "Pending" || x.Status == "Processing" && x.LeaseUntil <= now && x.Attempts < 3))
            .ExecuteUpdateAsync(s => s.SetProperty(x => x.Status, "Processing").SetProperty(x => x.LeaseToken, lease)
                .SetProperty(x => x.LeaseUntil, now.AddMinutes(15)).SetProperty(x => x.StartedAt, now)
                .SetProperty(x => x.Attempts, x => x.Attempts + 1).SetProperty(x => x.Error, (string?)null), stoppingToken);
        if (claimed == 0) return;
        var job = await db.ReportExportJobs.AsNoTracking().Where(x => x.Id == id).Select(ReportCenterService.JobMetadata).SingleAsync(stoppingToken);
        using var timeout = CancellationTokenSource.CreateLinkedTokenSource(stoppingToken);
        timeout.CancelAfter(TimeSpan.FromMinutes(5));
        try
        {
            if (!await CanGenerateAsync(job.CreatedBy, timeout.Token))
                throw new ReportCenterException(403, "Tài khoản không còn quyền tạo báo cáo hoặc đã bị khóa.");
            var definition = ReportCenterService.Deserialize(job.DefinitionJson);
            // Dates were resolved at queue time. Waiting overnight must not change the report period.
            var period = new ReportPeriod(job.FromDate, job.ToDate, definition.Granularity);
            var file = await workbook.BuildAsync(definition, period, job.Name, now, timeout.Token);
            timeout.Token.ThrowIfCancellationRequested();
            if (file.Content.Length > ReportCenterRules.MaxFileBytes)
                throw new ReportCenterException(400, "File vượt quá 10 MB. Hãy thu hẹp khoảng ngày hoặc số cột.");
            var completed = Now;
            await db.ReportExportJobs.Where(x => x.Id == id && x.Status == "Processing" && x.LeaseToken == lease)
                .ExecuteUpdateAsync(s => s.SetProperty(x => x.Status, "Completed").SetProperty(x => x.FileContent, file.Content)
                    .SetProperty(x => x.FileName, file.FileName).SetProperty(x => x.FileSize, file.Content.Length)
                    .SetProperty(x => x.RowCount, file.RowCount).SetProperty(x => x.CompletedAt, completed)
                    .SetProperty(x => x.ExpiresAt, completed.AddDays(ReportCenterRules.RetentionDays))
                    .SetProperty(x => x.LeaseUntil, (DateTime?)null).SetProperty(x => x.LeaseToken, (Guid?)null), stoppingToken);
        }
        catch (OperationCanceledException) when (stoppingToken.IsCancellationRequested) { throw; }
        catch (Exception ex)
        {
            logger.LogError(ex, "Report export {ReportJobId} failed", id);
            var message = ex is ReportCenterException known ? known.Message
                : ex is OperationCanceledException ? "Báo cáo xử lý quá 5 phút. Hãy thu hẹp bộ lọc rồi thử lại."
                : "Không thể tạo file báo cáo. Vui lòng thử lại; nếu tiếp tục lỗi hãy liên hệ quản trị viên.";
            await db.ReportExportJobs.Where(x => x.Id == id && x.Status == "Processing" && x.LeaseToken == lease)
                .ExecuteUpdateAsync(s => s.SetProperty(x => x.Status, "Failed").SetProperty(x => x.Error, message)
                    .SetProperty(x => x.CompletedAt, Now).SetProperty(x => x.LeaseToken, (Guid?)null)
                    .SetProperty(x => x.LeaseUntil, (DateTime?)null), stoppingToken);
        }
    }
}
