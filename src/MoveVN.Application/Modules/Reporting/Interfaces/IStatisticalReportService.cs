using MoveVN.Application.Modules.Reporting.DTOs;

namespace MoveVN.Application.Modules.Reporting.Interfaces;

public interface IStatisticalReportService
{
    Task<StatisticalReportResponse> GetAsync(ReportPeriod period, CancellationToken cancellationToken = default);
}
