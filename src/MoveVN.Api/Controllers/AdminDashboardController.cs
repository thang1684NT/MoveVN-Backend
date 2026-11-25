using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using MoveVN.Application.Common.Models;
using MoveVN.Application.Modules.AdminDashboard;

namespace MoveVN.Api.Controllers;

[Authorize(Roles = "Admin,Staff")]
[ApiController]
[Route("api/admin/dashboard")]
public class AdminDashboardController(IAdminDashboardService service) : BaseApiController
{
    [HttpGet("stats")]
    public async Task<ActionResult<ApiResponse<DashboardStatsResponse>>> GetStats([FromQuery] DateOnly? fromDate, [FromQuery] DateOnly? toDate, [FromQuery] bool promotionAllTime, CancellationToken ct)
    {
        try { return Success(await service.GetStatsAsync(fromDate, toDate, promotionAllTime, ct)); }
        catch (DashboardValidationException ex) { return BadRequest(ApiResponse<object>.Failed(ex.Code, ex.Message)); }
    }
}
