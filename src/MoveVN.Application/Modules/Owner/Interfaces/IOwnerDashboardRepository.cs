using MoveVN.Application.Modules.Owner.DTOs;

namespace MoveVN.Application.Modules.Owner.Interfaces;

public interface IOwnerDashboardRepository
{
    Task<OwnerDashboardStats> GetStatsAsync(long ownerId, CancellationToken ct = default);
}
