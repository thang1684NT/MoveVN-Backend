using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using MoveVN.Application.Common.Models;
using MoveVN.Application.Modules.Reporting.DTOs;
using MoveVN.Application.Modules.Reporting.Interfaces;

namespace MoveVN.Api.Controllers;

[Authorize(Roles = "Admin,Staff")]
[Route("api/reports/statistics/verification")]
public sealed class ReportVerificationController(IReportVerificationService service) : BaseApiController
{
    [HttpGet]
    public async Task<ActionResult<ApiResponse<VerificationExplorerReport>>> Get([FromQuery] ReportExplorerRequest request, CancellationToken ct)
    {
        ReportPeriod period;
        try { period = request.Validate(DateTime.UtcNow); }
        catch (ArgumentException ex) { return BadRequest(ApiResponse<VerificationExplorerReport>.Failed("REPORT_INVALID_FILTER", ex.Message)); }
        return Success(await service.ReadAsync(period, ct));
    }
}
