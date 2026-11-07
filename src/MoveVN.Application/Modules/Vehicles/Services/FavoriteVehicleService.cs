using MoveVN.Application.Common.Errors;
using MoveVN.Application.Common.Exceptions;
using MoveVN.Application.Common.Models;
using MoveVN.Application.Modules.Auth.Interfaces;
using MoveVN.Application.Modules.Vehicles.DTOs;
using MoveVN.Application.Modules.Vehicles.Interfaces;

namespace MoveVN.Application.Modules.Vehicles.Services;

public sealed class FavoriteVehicleService(IFavoriteVehicleRepository repository, ICurrentUserContext currentUser) : IFavoriteVehicleService
{
    private long CustomerId => currentUser.UserId ?? throw new AppException(ErrorCode.UNAUTHORIZED);
    public Task<List<long>> GetIdsAsync(CancellationToken ct) => repository.GetIdsAsync(CustomerId, ct);
    public Task<PagedResult<VehicleListItemResponse>> GetPagedAsync(int page, int pageSize, CancellationToken ct)
    {
        pageSize = Math.Clamp(pageSize, 1, 50);
        page = Math.Clamp(page, 1, int.MaxValue / pageSize);
        return repository.GetPagedAsync(CustomerId, page, pageSize, ct);
    }
    public Task<bool> AddAsync(long vehicleId, CancellationToken ct) => repository.AddAsync(CustomerId, vehicleId, ct);
    public Task RemoveAsync(long vehicleId, CancellationToken ct) => repository.RemoveAsync(CustomerId, vehicleId, ct);
}
