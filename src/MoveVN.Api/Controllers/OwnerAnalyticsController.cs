using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using MoveVN.Application.Common.Models;
using MoveVN.Application.Modules.Auth.Interfaces;
using MoveVN.Application.Modules.Owner.Analytics;

namespace MoveVN.Api.Controllers;

[Authorize(Roles = "Owner")]
[Route("api/owner/analytics")]
public sealed class OwnerAnalyticsController(IOwnerAnalyticsService service, ICurrentUserContext currentUser) : BaseApiController
{
    [HttpGet]
    public async Task<ActionResult<ApiResponse<OwnerAnalyticsResponse>>> Get([FromQuery] OwnerAnalyticsRequest request, CancellationToken ct)
    {
        if (currentUser.UserId is not > 0) return Unauthorized();
        try { return Success(await service.GetAsync(currentUser.UserId.Value, request, ct)); }
        catch (ArgumentException ex) { return BadRequest(ApiResponse<OwnerAnalyticsResponse>.Failed("OWNER_ANALYTICS_INVALID_FILTER", ex.Message)); }
        catch (KeyNotFoundException) { return NotFound(ApiResponse<OwnerAnalyticsResponse>.Failed("OWNER_VEHICLE_NOT_FOUND", "Không tìm thấy xe trong đội xe của bạn.")); }
    }

    [HttpGet("breakdown")]
    public async Task<ActionResult<ApiResponse<OwnerAnalyticsBreakdown>>> GetBreakdown([FromQuery] OwnerAnalyticsRequest request, CancellationToken ct)
    {
        if (currentUser.UserId is not > 0) return Unauthorized();
        try { return Success(await service.GetBreakdownAsync(currentUser.UserId.Value, request, ct)); }
        catch (ArgumentException ex) { return BadRequest(ApiResponse<OwnerAnalyticsBreakdown>.Failed("OWNER_ANALYTICS_INVALID_FILTER", ex.Message)); }
        catch (KeyNotFoundException) { return NotFound(ApiResponse<OwnerAnalyticsBreakdown>.Failed("OWNER_VEHICLE_NOT_FOUND", "Không tìm thấy xe trong đội xe của bạn.")); }
    }

    [HttpGet("export")]
    public async Task<IActionResult> Export([FromQuery] OwnerAnalyticsRequest request, CancellationToken ct)
    {
        if (currentUser.UserId is not > 0) return Unauthorized();
        try
        {
            var bytes = await service.ExportAsync(currentUser.UserId.Value, request, ct);
            return File(bytes, "application/vnd.openxmlformats-officedocument.spreadsheetml.sheet", "movevn-owner-analytics.xlsx");
        }
        catch (ArgumentException ex) { return BadRequest(ApiResponse<object>.Failed("OWNER_ANALYTICS_INVALID_FILTER", ex.Message)); }
        catch (KeyNotFoundException) { return NotFound(ApiResponse<object>.Failed("OWNER_VEHICLE_NOT_FOUND", "Không tìm thấy xe trong đội xe của bạn.")); }
    }
}
