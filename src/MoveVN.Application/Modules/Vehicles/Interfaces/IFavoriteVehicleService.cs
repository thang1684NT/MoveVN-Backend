using MoveVN.Application.Common.Models;
using MoveVN.Application.Modules.Vehicles.DTOs;

namespace MoveVN.Application.Modules.Vehicles.Interfaces;

public interface IFavoriteVehicleService
{
    Task<List<long>> GetIdsAsync(CancellationToken ct);
    Task<PagedResult<VehicleListItemResponse>> GetPagedAsync(int page, int pageSize, CancellationToken ct);
    Task<bool> AddAsync(long vehicleId, CancellationToken ct);
    Task RemoveAsync(long vehicleId, CancellationToken ct);
}
