using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using MoveVN.Application.Common.Models;
using MoveVN.Application.Modules.Auth.Interfaces;
using MoveVN.Application.Modules.ReportCenter;

namespace MoveVN.Api.Controllers;

[Authorize(Roles = "Admin,Staff")]
[Route("api/reports/center")]
public sealed class ReportCenterController(IReportCenterService service, ICurrentUserContext user) : BaseApiController
{
    private const string ExcelContentType = "application/vnd.openxmlformats-officedocument.spreadsheetml.sheet";
    [HttpGet("catalog")]
    public ActionResult<ApiResponse<ReportCenterCatalog>> Catalog()
        => Success(new ReportCenterCatalog(ReportCenterRules.Kinds, ReportCenterRules.MaxRows, ReportCenterRules.RetentionDays, "Asia/Ho_Chi_Minh"));
    [HttpGet("templates")]
    public Task<IActionResult> Templates(CancellationToken ct) => Handle(() => service.TemplatesAsync(UserId, ct));
    [HttpPost("templates")]
    public Task<IActionResult> CreateTemplate(SaveReportTemplateRequest request, CancellationToken ct)
        => Handle(() => service.SaveTemplateAsync(UserId, null, request, ct));
    [HttpPut("templates/{id:guid}")]
    public Task<IActionResult> UpdateTemplate(Guid id, SaveReportTemplateRequest request, CancellationToken ct)
        => Handle(() => service.SaveTemplateAsync(UserId, id, request, ct));
    [HttpDelete("templates/{id:guid}")]
    public Task<IActionResult> DeleteTemplate(Guid id, CancellationToken ct)
        => Handle(async () => { await service.DeleteTemplateAsync(UserId, id, ct); return new { deleted = true }; });
    [HttpGet("jobs")]
    public Task<IActionResult> Jobs([FromQuery] ReportJobListRequest request, CancellationToken ct)
        => Handle(() => service.JobsAsync(UserId, request, ct));
    [HttpPost("jobs")]
    public Task<IActionResult> CreateExport(CreateReportExportRequest request, CancellationToken ct)
        => Handle(() => service.CreateExportAsync(UserId, request, ct), StatusCodes.Status202Accepted);
    [HttpPost("jobs/{id:guid}/retry")]
    public Task<IActionResult> Retry(Guid id, CancellationToken ct) => Handle(() => service.RetryAsync(UserId, id, ct));
    [HttpPost("jobs/{id:guid}/cancel")]
    public Task<IActionResult> Cancel(Guid id, CancellationToken ct)
        => Handle(async () => { await service.CancelAsync(UserId, id, ct); return new { cancelled = true }; });
    [HttpGet("jobs/{id:guid}/download")]
    public async Task<IActionResult> Download(Guid id, CancellationToken ct)
    {
        try
        {
            var file = await service.DownloadAsync(UserId, id, ct);
            Response.Headers.CacheControl = "no-store";
            return File(file.Content, ExcelContentType, file.FileName);
        }
        catch (ReportCenterException ex) { return Failure(ex); }
    }
    [HttpGet("schedules")]
    public Task<IActionResult> Schedules(CancellationToken ct) => Handle(() => service.SchedulesAsync(UserId, ct));
    [HttpPost("schedules")]
    public Task<IActionResult> CreateSchedule(SaveReportScheduleRequest request, CancellationToken ct)
        => Handle(() => service.SaveScheduleAsync(UserId, null, request, ct));
    [HttpPut("schedules/{id:guid}")]
    public Task<IActionResult> UpdateSchedule(Guid id, SaveReportScheduleRequest request, CancellationToken ct)
        => Handle(() => service.SaveScheduleAsync(UserId, id, request, ct));
    [HttpDelete("schedules/{id:guid}")]
    public Task<IActionResult> DeleteSchedule(Guid id, CancellationToken ct)
        => Handle(async () => { await service.DeleteScheduleAsync(UserId, id, ct); return new { deleted = true }; });

    private long UserId => user.UserId ?? throw new ReportCenterException(401, "Phiên đăng nhập không hợp lệ.");
    private ObjectResult Failure(ReportCenterException ex)
        => StatusCode(ex.StatusCode, ApiResponse<object>.Failed("REPORT_CENTER_ERROR", ex.Message));
    private async Task<IActionResult> Handle<T>(Func<Task<T>> action, int status = 200)
    {
        try { return StatusCode(status, ApiResponse<T>.Succeeded(await action())); }
        catch (ReportCenterException ex) { return Failure(ex); }
    }
}
