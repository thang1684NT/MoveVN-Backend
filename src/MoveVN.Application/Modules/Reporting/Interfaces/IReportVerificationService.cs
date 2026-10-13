using MoveVN.Application.Modules.Reporting.DTOs;

namespace MoveVN.Application.Modules.Reporting.Interfaces;

public interface IReportVerificationService
{
    Task<VerificationExplorerReport> ReadAsync(ReportPeriod period, CancellationToken ct = default);
}
