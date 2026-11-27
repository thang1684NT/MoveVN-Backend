using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using MoveVN.Application.Common.Models;
using MoveVN.Application.Modules.Admin.DTOs;
using MoveVN.Application.Modules.Admin.Interfaces;

namespace MoveVN.Api.Controllers.Staff;

[Authorize(Roles = "Staff")]
[Route("api/staff/posts")]
public sealed class PostStatsController(IAdminPostManagementService service) : BaseApiController
{
    [HttpGet("stats")]
    public async Task<ActionResult<ApiResponse<AdminPostStatsResponse>>> GetStats([FromQuery] int days = 30,
        [FromQuery] string? vehicleType = null, CancellationToken ct = default)
        => Success(await service.GetPostStatsAsync(ct, days, vehicleType));
}
