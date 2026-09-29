using MoveVN.Application.Modules.Finance.DTOs;

namespace MoveVN.Application.Modules.Finance.Interfaces;

public interface IFinanceService
{
    Task<FinanceOverviewResponse> GetOverviewAsync(CancellationToken ct = default);
    Task<RevenueReportResponse> GetRevenueReportAsync(DateTime from, DateTime to, string granularity, CancellationToken ct = default);
}
