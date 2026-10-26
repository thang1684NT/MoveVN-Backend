using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using System.ComponentModel.DataAnnotations;
using MoveVN.Application.Common.Errors;
using MoveVN.Application.Common.Exceptions;
using MoveVN.Application.Modules.Auth.Interfaces;
using MoveVN.Infrastructure.Services;

namespace MoveVN.Api.Controllers;

[Authorize(Roles = "Customer,Owner")]
[Route("api/vehicle-availability-alerts")]
public class VehicleAvailabilityAlertsController(VehicleAvailabilityAlertService service, ICurrentUserContext user) : BaseApiController
{
    public record RegisterRequest([Range(1, long.MaxValue)] long VehicleId, DateTime StartDate, DateTime EndDate);
    private long UserId => user.UserId is > 0 ? user.UserId.Value : throw new AppException(ErrorCode.UNAUTHORIZED);

    [HttpGet]
    public async Task<IActionResult> List(long? vehicleId, int page = 1, int pageSize = 20, CancellationToken ct = default) =>
        Ok(MoveVN.Application.Common.Models.ApiResponse<object>.Succeeded(await service.ListAsync(UserId, vehicleId, page, pageSize, ct)));

    [HttpPost]
    public async Task<IActionResult> Register(RegisterRequest request, CancellationToken ct)
    {
        var alert = await service.RegisterAsync(UserId, request.VehicleId, request.StartDate, request.EndDate, ct);
        return Ok(MoveVN.Application.Common.Models.ApiResponse<object>.Succeeded(new { alert.Id, alert.VehicleId, alert.StartDate, alert.EndDate, alert.Status }));
    }

    [HttpDelete("{id:long}")]
    public async Task<IActionResult> Cancel(long id, CancellationToken ct) =>
        await service.CancelAsync(UserId, id, ct) ? Ok(MoveVN.Application.Common.Models.ApiResponse<object>.Succeeded(new { id })) : NotFound();
}
