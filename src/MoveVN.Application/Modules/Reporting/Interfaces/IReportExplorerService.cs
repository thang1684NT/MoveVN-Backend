using MoveVN.Application.Modules.Reporting.DTOs;

namespace MoveVN.Application.Modules.Reporting.Interfaces;

public interface IReportExplorerService
{
    Task<BookingExplorerReport> BookingsAsync(ReportPeriod period, ReportExplorerRequest request, CancellationToken ct = default);
    Task<VehicleExplorerReport> VehiclesAsync(ReportPeriod period, ReportExplorerRequest request, CancellationToken ct = default);
    Task<UserExplorerReport> UsersAsync(ReportPeriod period, ReportExplorerRequest request, CancellationToken ct = default);
}

public interface IReportActivityReader
{
    Task<AccountActivityReport> ReadAsync(ReportPeriod period, CancellationToken ct = default);
}
