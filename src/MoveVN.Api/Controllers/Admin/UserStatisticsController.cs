using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using MoveVN.Application.Common.Models;
using MoveVN.Application.Modules.Admin.DTOs;
using MoveVN.Application.Modules.Admin.Interfaces;

namespace MoveVN.Api.Controllers.Admin;

[Authorize(Roles = "Admin")]
[Route("api/admin/users/statistics")]
public sealed class UserStatisticsController(IAdminUserStatisticsService service) : BaseApiController
{
    [HttpGet]
    public async Task<ActionResult<ApiResponse<AdminUserStatisticsResponse>>> Get(
        [FromQuery] AdminUserStatisticsRequest request, CancellationToken ct)
    {
        try
        {
            var period = request.Validate(DateTime.UtcNow);
            return Success(await service.GetAsync(period, request.Role, ct));
        }
        catch (ArgumentException ex)
        {
            return BadRequest(ApiResponse<AdminUserStatisticsResponse>.Failed("USER_STATISTICS_INVALID_FILTER", ex.Message));
        }
    }
}
