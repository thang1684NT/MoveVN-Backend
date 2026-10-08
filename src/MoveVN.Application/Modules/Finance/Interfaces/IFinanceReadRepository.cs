using MoveVN.Application.Modules.Finance.DTOs;

namespace MoveVN.Application.Modules.Finance.Interfaces;

public interface IFinanceReadRepository
{
    Task<FinanceOverviewResponse> GetOverviewAsync(DateTime? fromUtc, DateTime? toExclusiveUtc, CancellationToken ct);
    Task<List<RevenueDailyTotal>> GetDailyRevenueAsync(DateTime fromUtc, DateTime toExclusiveUtc, CancellationToken ct);
    Task<FinanceDetailResponse> GetDetailsAsync(FinanceDetailRequest request, DateTime? fromUtc, DateTime? toExclusiveUtc, CancellationToken ct);
}
