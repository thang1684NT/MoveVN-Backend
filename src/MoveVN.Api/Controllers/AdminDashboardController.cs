using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using MoveVN.Application.Common.Models;
using MoveVN.Application.Modules.AdminDashboard;
using MoveVN.Application.Modules.Auth.Interfaces;

namespace MoveVN.Api.Controllers;

[Authorize(Roles = "Admin,Staff")]
[ApiController]
[Route("api/admin/dashboard")]
public class AdminDashboardController(IAdminDashboardService service, IOperationsWorkspaceRepository workspace, ICurrentUserContext currentUser) : BaseApiController
{
    [HttpGet("workspace")]
    public async Task<ActionResult<ApiResponse<OperationsWorkspace>>> GetWorkspace([FromQuery] string scope = "all", CancellationToken ct = default)
    {
        if (currentUser.UserId is not { } userId) return Unauthorized();
        if (scope is not ("all" or "mine" or "unassigned"))
            return BadRequest(ApiResponse<object>.Failed("INVALID_WORKSPACE_SCOPE", "Invalid operations workspace scope."));
        return Success(await workspace.GetAsync(userId, User.IsInRole("Admin"), scope, ct));
    }

    [HttpGet("stats")]
    public async Task<ActionResult<ApiResponse<DashboardStatsResponse>>> GetStats([FromQuery] DateOnly? fromDate, [FromQuery] DateOnly? toDate, [FromQuery] bool promotionAllTime, CancellationToken ct)
    {
        try { return Success(await service.GetStatsAsync(fromDate, toDate, promotionAllTime, ct)); }
        catch (DashboardValidationException ex) { return BadRequest(ApiResponse<object>.Failed(ex.Code, ex.Message)); }
    }
}
