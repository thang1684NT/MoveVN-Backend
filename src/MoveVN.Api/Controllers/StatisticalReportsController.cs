using System.Text;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using MoveVN.Application.Common.Models;
using MoveVN.Application.Modules.Reporting.DTOs;
using MoveVN.Application.Modules.Reporting.Interfaces;
using MoveVN.Application.Modules.Reporting.Services;

namespace MoveVN.Api.Controllers;

[Authorize(Roles = "Admin,Staff")]
[Route("api/reports/statistics")]
public sealed class StatisticalReportsController(IStatisticalReportService service) : BaseApiController
{
    [HttpGet]
    public async Task<ActionResult<ApiResponse<StatisticalReportResponse>>> Get(
        [FromQuery] StatisticalReportRequest request, CancellationToken cancellationToken)
    {
        ReportPeriod period;
        try { period = ReportPeriod.Create(request, DateTime.UtcNow); }
        catch (ArgumentException ex)
        {
            return BadRequest(ApiResponse<StatisticalReportResponse>.Failed("REPORT_INVALID_FILTER", ex.Message));
        }
        return Success(await service.GetAsync(period, cancellationToken));
    }

    [HttpGet("export")]
    public async Task<IActionResult> Export([FromQuery] StatisticalReportRequest request, CancellationToken cancellationToken)
    {
        ReportPeriod period;
        try { period = ReportPeriod.Create(request, DateTime.UtcNow); }
        catch (ArgumentException ex)
        {
            return BadRequest(ApiResponse<object>.Failed("REPORT_INVALID_FILTER", ex.Message));
        }
        var report = await service.GetAsync(period, cancellationToken);
        // UTF-8 BOM allows Excel on Windows to open Vietnamese text correctly.
        var encoding = new UTF8Encoding(true);
        var bytes = encoding.GetPreamble().Concat(encoding.GetBytes(StatisticalReportCsv.Render(report))).ToArray();
        return File(bytes, "text/csv; charset=utf-8", $"movevn-report-{period.FromDate:yyyyMMdd}-{period.ToDate:yyyyMMdd}.csv");
    }
}
