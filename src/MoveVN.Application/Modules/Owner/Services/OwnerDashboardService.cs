using MoveVN.Application.Common.Errors;
using MoveVN.Application.Common.Exceptions;
using MoveVN.Application.Modules.Auth.Interfaces;
using MoveVN.Application.Modules.Owner.DTOs;
using MoveVN.Application.Modules.Owner.Interfaces;

namespace MoveVN.Application.Modules.Owner.Services;

public sealed class OwnerDashboardService(IOwnerDashboardRepository repository, ICurrentUserContext currentUser) : IOwnerDashboardService
{
    public Task<OwnerDashboardStats> GetStatsAsync(CancellationToken ct = default)
        => repository.GetStatsAsync(currentUser.UserId ?? throw new AppException(ErrorCode.UNAUTHORIZED), ct);
}
