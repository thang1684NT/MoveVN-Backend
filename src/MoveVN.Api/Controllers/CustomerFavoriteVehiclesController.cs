using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using MoveVN.Application.Common.Models;
using MoveVN.Application.Modules.Vehicles.DTOs;
using MoveVN.Application.Modules.Vehicles.Interfaces;

namespace MoveVN.Api.Controllers;

[Authorize(Roles = "Customer")]
[Route("api/customer/favorite-vehicles")]
public class CustomerFavoriteVehiclesController(IFavoriteVehicleService service) : BaseApiController
{
    [HttpGet("ids")]
    public async Task<ActionResult<ApiResponse<List<long>>>> GetIds(CancellationToken ct)
        => Success(await service.GetIdsAsync(ct));

    [HttpGet]
    public async Task<ActionResult<ApiResponse<PagedResult<VehicleListItemResponse>>>> GetAll(
        [FromQuery] int page = 1, [FromQuery] int pageSize = 12, CancellationToken cancellationToken = default)
        => Success(await service.GetPagedAsync(page, pageSize, cancellationToken));

    [HttpPut("{vehicleId:long}")]
    public async Task<ActionResult<ApiResponse<object>>> Add(long vehicleId, CancellationToken ct)
    {
        if (!await service.AddAsync(vehicleId, ct)) return NotFound();
        return Success<object>(new { vehicleId, isFavorite = true }, "Đã thêm xe vào danh sách yêu thích.");
    }

    [HttpDelete("{vehicleId:long}")]
    public async Task<ActionResult<ApiResponse<object>>> Remove(long vehicleId, CancellationToken ct)
    {
        await service.RemoveAsync(vehicleId, ct);
        return Success<object>(new { vehicleId, isFavorite = false }, "Đã bỏ xe khỏi danh sách yêu thích.");
    }
}
