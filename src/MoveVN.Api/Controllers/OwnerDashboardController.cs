using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using MoveVN.Application.Common.Models;
using MoveVN.Application.Modules.Owner.DTOs;
using MoveVN.Application.Modules.Owner.Interfaces;

namespace MoveVN.Api.Controllers;

[Authorize(Roles = "Owner")]
[ApiController]
[Route("api/owner/dashboard")]
public class OwnerDashboardController(IOwnerDashboardService service) : BaseApiController
{
    [HttpGet("stats")]
    public async Task<ActionResult<ApiResponse<OwnerDashboardStats>>> GetStats(CancellationToken ct)
        => Success(await service.GetStatsAsync(ct));
}
