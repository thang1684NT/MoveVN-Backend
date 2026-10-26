using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using MoveVN.Application.Common.Models;
using MoveVN.Application.Modules.Owner.Analytics;

namespace MoveVN.Api.Controllers;

[Authorize(Roles = "Admin,Staff")]
[Route("api/admin/vehicle-analytics")]
public sealed class AdminVehicleAnalyticsController(IAdminVehicleAnalyticsService service) : BaseApiController
{
    [HttpGet]
    public async Task<ActionResult<ApiResponse<OwnerAnalyticsResponse>>> Get([FromQuery] OwnerAnalyticsRequest request, CancellationToken ct)
    {
        try { return Success(await service.GetAsync(request, ct)); }
        catch (ArgumentException ex) { return BadRequest(ApiResponse<OwnerAnalyticsResponse>.Failed("VEHICLE_ANALYTICS_INVALID_FILTER", ex.Message)); }
        catch (KeyNotFoundException) { return NotFound(ApiResponse<OwnerAnalyticsResponse>.Failed("VEHICLE_NOT_FOUND", "Không tìm thấy xe.")); }
    }

    [HttpGet("export")]
    public async Task<IActionResult> Export([FromQuery] OwnerAnalyticsRequest request, CancellationToken ct)
    {
        try { return File(await service.ExportAsync(request, ct), "application/vnd.openxmlformats-officedocument.spreadsheetml.sheet", "movevn-vehicle-analytics.xlsx"); }
        catch (ArgumentException ex) { return BadRequest(ApiResponse<object>.Failed("VEHICLE_ANALYTICS_INVALID_FILTER", ex.Message)); }
        catch (KeyNotFoundException) { return NotFound(ApiResponse<object>.Failed("VEHICLE_NOT_FOUND", "Không tìm thấy xe.")); }
    }
}
