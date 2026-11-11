using MoveVN.Application.Common.Models;
using MoveVN.Application.Modules.Vehicles.DTOs;

namespace MoveVN.Application.Modules.Vehicles.Interfaces;

public interface IFavoriteVehicleRepository
{
    Task<List<long>> GetIdsAsync(long customerId, CancellationToken ct);
    Task<PagedResult<VehicleListItemResponse>> GetPagedAsync(long customerId, int page, int pageSize, CancellationToken ct);
    Task<bool> AddAsync(long customerId, long vehicleId, CancellationToken ct);
    Task RemoveAsync(long customerId, long vehicleId, CancellationToken ct);
}
