using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using MoveVN.Application.Common.Models;
using MoveVN.Application.Modules.Reporting.DTOs;
using MoveVN.Application.Modules.Reporting.Interfaces;

namespace MoveVN.Api.Controllers;

[Authorize(Roles = "Admin,Staff")]
[Route("api/reports/statistics")]
public sealed class ReportExplorerController(IReportExplorerService service) : BaseApiController
{
    [HttpGet("bookings")]
    public Task<ActionResult<ApiResponse<BookingExplorerReport>>> Bookings([FromQuery] ReportExplorerRequest request, CancellationToken ct)
        => Query(request, (period, token) => service.BookingsAsync(period, request, token), ct);

    [HttpGet("vehicles")]
    public Task<ActionResult<ApiResponse<VehicleExplorerReport>>> Vehicles([FromQuery] ReportExplorerRequest request, CancellationToken ct)
        => Query(request, (period, token) => service.VehiclesAsync(period, request, token), ct);

    [HttpGet("users")]
    public Task<ActionResult<ApiResponse<UserExplorerReport>>> Users([FromQuery] ReportExplorerRequest request, CancellationToken ct)
        => Query(request, (period, token) => service.UsersAsync(period, request, token), ct);

    private async Task<ActionResult<ApiResponse<T>>> Query<T>(ReportExplorerRequest request,
        Func<ReportPeriod, CancellationToken, Task<T>> query, CancellationToken ct)
    {
        ReportPeriod period;
        try { period = request.Validate(DateTime.UtcNow); }
        catch (ArgumentException ex) { return BadRequest(ApiResponse<T>.Failed("REPORT_INVALID_FILTER", ex.Message)); }
        return Success(await query(period, ct));
    }
}
