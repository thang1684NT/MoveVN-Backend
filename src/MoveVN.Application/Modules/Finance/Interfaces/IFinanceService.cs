using MoveVN.Application.Modules.Finance.DTOs;

namespace MoveVN.Application.Modules.Finance.Interfaces;

public interface IFinanceService
{
    Task<FinanceOverviewResponse> GetOverviewAsync(DateTime? from = null, DateTime? to = null, CancellationToken ct = default);
    Task<FinanceDetailResponse> GetDetailsAsync(FinanceDetailRequest request, CancellationToken ct = default);
    Task<RevenueReportResponse> GetRevenueReportAsync(DateTime from, DateTime to, string granularity, CancellationToken ct = default);
    Task<FinanceAlertResponse> GetAlertsAsync(CancellationToken ct = default);
}
