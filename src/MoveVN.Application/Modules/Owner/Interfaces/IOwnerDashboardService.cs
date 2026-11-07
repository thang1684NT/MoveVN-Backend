using MoveVN.Application.Modules.Owner.DTOs;

namespace MoveVN.Application.Modules.Owner.Interfaces;

public interface IOwnerDashboardService
{
    Task<OwnerDashboardStats> GetStatsAsync(CancellationToken ct = default);
}
