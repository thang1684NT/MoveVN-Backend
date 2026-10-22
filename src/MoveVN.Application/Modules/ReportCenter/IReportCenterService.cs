using MoveVN.Application.Common.Models;
using MoveVN.Application.Modules.Reporting.DTOs;

namespace MoveVN.Application.Modules.ReportCenter;

public interface IReportCenterService
{
    Task<List<ReportTemplateResponse>> TemplatesAsync(long userId, CancellationToken ct);
    Task<ReportTemplateResponse> SaveTemplateAsync(long userId, Guid? id, SaveReportTemplateRequest request, CancellationToken ct);
    Task DeleteTemplateAsync(long userId, Guid id, CancellationToken ct);
    Task<ReportExportResponse> CreateExportAsync(long userId, CreateReportExportRequest request, CancellationToken ct);
    Task<PagedResult<ReportExportResponse>> JobsAsync(long userId, ReportJobListRequest request, CancellationToken ct);
    Task<ReportFile> DownloadAsync(long userId, Guid id, CancellationToken ct);
    Task<ReportExportResponse> RetryAsync(long userId, Guid id, CancellationToken ct);
    Task CancelAsync(long userId, Guid id, CancellationToken ct);
    Task<List<ReportScheduleResponse>> SchedulesAsync(long userId, CancellationToken ct);
    Task<ReportScheduleResponse> SaveScheduleAsync(long userId, Guid? id, SaveReportScheduleRequest request, CancellationToken ct);
    Task DeleteScheduleAsync(long userId, Guid id, CancellationToken ct);
}
public interface IReportWorkbookBuilder
{
    Task<ReportFile> BuildAsync(ReportDefinition definition, ReportPeriod period, string name, DateTime generatedAt, CancellationToken ct);
}
public interface IReportCenterProcessor
{
    Task TickAsync(CancellationToken ct);
}
