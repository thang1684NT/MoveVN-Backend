using System.Linq.Expressions;
using System.Text.Json;
using Microsoft.EntityFrameworkCore;
using MoveVN.Application.Common.Models;
using MoveVN.Application.Modules.ReportCenter;
using MoveVN.Domain.Entities;
using MoveVN.Infrastructure.Persistence;

namespace MoveVN.Infrastructure.Services.ReportCenter;

public sealed class ReportCenterService(AppDbContext db, TimeProvider clock) : IReportCenterService
{
    private DateTime Now => clock.GetUtcNow().UtcDateTime;
    internal static string Serialize(ReportDefinition definition) => JsonSerializer.Serialize(definition);
    internal static ReportDefinition Deserialize(string json) => JsonSerializer.Deserialize<ReportDefinition>(json)
        ?? throw new ReportCenterException(400, "Cấu hình báo cáo không hợp lệ.");
    private static ReportCenterException Missing() => new(404, "Không tìm thấy báo cáo hoặc bạn không có quyền truy cập.");

    public async Task<List<ReportTemplateResponse>> TemplatesAsync(long userId, CancellationToken ct)
        => (await db.ReportTemplates.AsNoTracking().Where(x => x.CreatedBy == userId).OrderByDescending(x => x.UpdatedAt)
            .ThenBy(x => x.Id).ToListAsync(ct)).Select(TemplateResponse).ToList();

    public async Task<ReportTemplateResponse> SaveTemplateAsync(long userId, Guid? id, SaveReportTemplateRequest request, CancellationToken ct)
    {
        var name = ReportCenterRules.ValidateName(request.Name);
        ReportCenterRules.Validate(request.Definition, Now);
        var template = id.HasValue ? await db.ReportTemplates.SingleOrDefaultAsync(x => x.Id == id && x.CreatedBy == userId, ct)
            ?? throw Missing() : new ReportTemplate { Id = Guid.NewGuid(), CreatedBy = userId, CreatedAt = Now };
        if (!id.HasValue && await db.ReportTemplates.CountAsync(x => x.CreatedBy == userId, ct) >= 50)
            throw new ReportCenterException(409, "Bạn đã có 50 mẫu. Hãy xóa mẫu không còn sử dụng.");
        if (id.HasValue && request.Definition.RangeMode == "custom"
            && await db.ReportSchedules.AnyAsync(x => x.TemplateId == id && x.Enabled, ct))
            throw new ReportCenterException(409, "Hãy tạm dừng lịch dùng mẫu này trước khi đổi sang khoảng ngày cố định.");
        template.Name = name;
        template.DefinitionJson = Serialize(request.Definition);
        template.UpdatedAt = Now;
        if (!id.HasValue) db.ReportTemplates.Add(template);
        await db.SaveChangesAsync(ct);
        return TemplateResponse(template);
    }

    public async Task DeleteTemplateAsync(long userId, Guid id, CancellationToken ct)
    {
        var template = await db.ReportTemplates.SingleOrDefaultAsync(x => x.Id == id && x.CreatedBy == userId, ct) ?? throw Missing();
        if (await db.ReportSchedules.AnyAsync(x => x.TemplateId == id, ct))
            throw new ReportCenterException(409, "Mẫu đang được dùng trong lịch tự động. Hãy xóa lịch đó trước.");
        db.ReportTemplates.Remove(template);
        try { await db.SaveChangesAsync(ct); }
        catch (DbUpdateException) { throw new ReportCenterException(409, "Mẫu đang được dùng trong lịch tự động."); }
    }

    public async Task<ReportExportResponse> CreateExportAsync(long userId, CreateReportExportRequest request, CancellationToken ct)
    {
        var name = ReportCenterRules.ValidateName(request.Name);
        var period = ReportCenterRules.Validate(request.Definition, Now);
        if (await db.ReportExportJobs.CountAsync(x => x.CreatedBy == userId && (x.Status == "Pending" || x.Status == "Processing"), ct) >= 10)
            throw new ReportCenterException(409, "Bạn đang có 10 báo cáo chờ xử lý. Vui lòng đợi trước khi tạo thêm.");
        var job = NewJob(userId, name, request.Definition, period.FromDate, period.ToDate, Now);
        db.ReportExportJobs.Add(job);
        await db.SaveChangesAsync(ct);
        return JobResponse(job, Now);
    }

    public async Task<PagedResult<ReportExportResponse>> JobsAsync(long userId, ReportJobListRequest request, CancellationToken ct)
    {
        if (request.Page is < 1 or > 100000 || request.PageSize is < 1 or > 50
            || !string.IsNullOrEmpty(request.Status) && !ReportCenterRules.JobStatuses.Contains(request.Status))
            throw new ReportCenterException(400, "Phân trang hoặc trạng thái báo cáo không hợp lệ.");
        var query = db.ReportExportJobs.AsNoTracking().Where(x => x.CreatedBy == userId);
        if (!string.IsNullOrEmpty(request.Status)) query = query.Where(x => x.Status == request.Status);
        var total = await query.CountAsync(ct);
        // Never load bytea file payloads into the history list.
        var items = await query.OrderByDescending(x => x.CreatedAt).ThenBy(x => x.Id)
            .Skip((request.Page - 1) * request.PageSize).Take(request.PageSize).Select(JobMetadata).ToListAsync(ct);
        return new() { Items = items.Select(x => JobResponse(x, Now)).ToList(), TotalCount = total, Page = request.Page, PageSize = request.PageSize };
    }

    public async Task<ReportFile> DownloadAsync(long userId, Guid id, CancellationToken ct)
    {
        var job = await db.ReportExportJobs.AsNoTracking().SingleOrDefaultAsync(x => x.Id == id && x.CreatedBy == userId, ct) ?? throw Missing();
        if (job.Status != "Completed") throw new ReportCenterException(409, "File báo cáo chưa sẵn sàng.");
        if (job.ExpiresAt <= Now || job.FileContent is null)
            throw new ReportCenterException(410, "File đã hết hạn lưu trữ. Bạn có thể tạo lại báo cáo với cùng bộ lọc.");
        return new(job.FileContent, job.FileName!, job.RowCount ?? 0);
    }

    public async Task<ReportExportResponse> RetryAsync(long userId, Guid id, CancellationToken ct)
    {
        var exists = await db.ReportExportJobs.AsNoTracking().Where(x => x.Id == id && x.CreatedBy == userId).Select(JobMetadata).SingleOrDefaultAsync(ct) ?? throw Missing();
        if (await db.ReportExportJobs.CountAsync(x => x.CreatedBy == userId && (x.Status == "Pending" || x.Status == "Processing"), ct) >= 10)
            throw new ReportCenterException(409, "Bạn đang có 10 báo cáo chờ xử lý. Vui lòng đợi trước khi thử lại.");
        var updated = await db.ReportExportJobs.Where(x => x.Id == id && x.CreatedBy == userId && x.Status == "Failed")
            .ExecuteUpdateAsync(s => s.SetProperty(x => x.Status, "Pending").SetProperty(x => x.Attempts, 0)
                .SetProperty(x => x.Error, (string?)null).SetProperty(x => x.LeaseToken, (Guid?)null)
                .SetProperty(x => x.LeaseUntil, (DateTime?)null).SetProperty(x => x.StartedAt, (DateTime?)null)
                .SetProperty(x => x.CompletedAt, (DateTime?)null), ct);
        if (updated == 0) throw new ReportCenterException(409, "Chỉ báo cáo thất bại mới có thể thử lại.");
        exists.Status = "Pending"; exists.Error = null; exists.Attempts = 0; exists.StartedAt = null; exists.CompletedAt = null;
        return JobResponse(exists, Now);
    }

    public async Task CancelAsync(long userId, Guid id, CancellationToken ct)
    {
        if (!await db.ReportExportJobs.AnyAsync(x => x.Id == id && x.CreatedBy == userId, ct)) throw Missing();
        var changed = await db.ReportExportJobs.Where(x => x.Id == id && x.CreatedBy == userId && (x.Status == "Pending" || x.Status == "Processing"))
            .ExecuteUpdateAsync(s => s.SetProperty(x => x.Status, "Cancelled").SetProperty(x => x.LeaseToken, (Guid?)null)
                .SetProperty(x => x.LeaseUntil, (DateTime?)null).SetProperty(x => x.CompletedAt, Now), ct);
        if (changed == 0) throw new ReportCenterException(409, "Báo cáo đã kết thúc, không thể hủy.");
    }

    public async Task<List<ReportScheduleResponse>> SchedulesAsync(long userId, CancellationToken ct)
    {
        var rows = await (from s in db.ReportSchedules.AsNoTracking()
                          join t in db.ReportTemplates.AsNoTracking() on s.TemplateId equals t.Id
                          where s.CreatedBy == userId
                          orderby s.CreatedAt descending, s.Id
                          select new { Schedule = s, TemplateName = t.Name }).ToListAsync(ct);
        return rows.Select(x => ScheduleResponse(x.Schedule, x.TemplateName)).ToList();
    }

    public async Task<ReportScheduleResponse> SaveScheduleAsync(long userId, Guid? id, SaveReportScheduleRequest request, CancellationToken ct)
    {
        var name = ReportCenterRules.ValidateName(request.Name);
        var nextRun = ReportCenterRules.NextRun(request.Frequency, request.Day, request.Hour, Now);
        var template = await db.ReportTemplates.AsNoTracking().SingleOrDefaultAsync(x => x.Id == request.TemplateId && x.CreatedBy == userId, ct) ?? throw Missing();
        ReportCenterRules.Validate(Deserialize(template.DefinitionJson), Now, scheduled: true);
        var schedule = id.HasValue ? await db.ReportSchedules.SingleOrDefaultAsync(x => x.Id == id && x.CreatedBy == userId, ct)
            ?? throw Missing() : new ReportSchedule { Id = Guid.NewGuid(), CreatedBy = userId, CreatedAt = Now };
        if (!id.HasValue && await db.ReportSchedules.CountAsync(x => x.CreatedBy == userId, ct) >= 20)
            throw new ReportCenterException(409, "Mỗi tài khoản được lưu tối đa 20 lịch báo cáo.");
        schedule.Name = name; schedule.TemplateId = template.Id; schedule.Frequency = request.Frequency;
        schedule.Day = request.Day; schedule.Hour = request.Hour; schedule.Enabled = request.Enabled;
        schedule.NextRunAt = nextRun; schedule.UpdatedAt = Now;
        if (!id.HasValue) db.ReportSchedules.Add(schedule);
        await db.SaveChangesAsync(ct);
        return ScheduleResponse(schedule, template.Name);
    }

    public async Task DeleteScheduleAsync(long userId, Guid id, CancellationToken ct)
    {
        var schedule = await db.ReportSchedules.SingleOrDefaultAsync(x => x.Id == id && x.CreatedBy == userId, ct) ?? throw Missing();
        db.ReportSchedules.Remove(schedule);
        await db.SaveChangesAsync(ct);
    }

    internal static ReportExportJob NewJob(long userId, string name, ReportDefinition definition, DateOnly from, DateOnly to, DateTime now)
        => new() { Id = Guid.NewGuid(), CreatedBy = userId, Name = name, Kind = definition.Kind,
            DefinitionJson = Serialize(definition), FromDate = from, ToDate = to, CreatedAt = now };
    private static ReportTemplateResponse TemplateResponse(ReportTemplate template)
        => new(template.Id, template.Name, Deserialize(template.DefinitionJson), template.CreatedAt, template.UpdatedAt);
    private static ReportScheduleResponse ScheduleResponse(ReportSchedule schedule, string templateName)
        => new(schedule.Id, schedule.Name, schedule.TemplateId, templateName, schedule.Frequency,
            schedule.Day, schedule.Hour, schedule.Enabled, schedule.NextRunAt, schedule.LastRunAt);
    internal static ReportExportResponse JobResponse(ReportExportJob job, DateTime now)
        => new(job.Id, job.Name, job.Kind, job.Status, Deserialize(job.DefinitionJson), job.FromDate, job.ToDate,
            job.ScheduleId, job.ScheduledFor, job.Attempts, job.RowCount, job.FileName, job.FileSize, job.Error,
            job.CreatedAt, job.StartedAt, job.CompletedAt, job.ExpiresAt,
            job.Status == "Completed" && job.ExpiresAt > now && job.FileSize > 0);
    internal static readonly Expression<Func<ReportExportJob, ReportExportJob>> JobMetadata = x => new ReportExportJob
    {
        Id = x.Id, CreatedBy = x.CreatedBy, Name = x.Name, Kind = x.Kind, DefinitionJson = x.DefinitionJson,
        FromDate = x.FromDate, ToDate = x.ToDate, ScheduleId = x.ScheduleId, ScheduledFor = x.ScheduledFor,
        Status = x.Status, Attempts = x.Attempts, Error = x.Error, RowCount = x.RowCount, FileName = x.FileName,
        FileSize = x.FileSize, CreatedAt = x.CreatedAt, StartedAt = x.StartedAt, CompletedAt = x.CompletedAt, ExpiresAt = x.ExpiresAt
    };
}
