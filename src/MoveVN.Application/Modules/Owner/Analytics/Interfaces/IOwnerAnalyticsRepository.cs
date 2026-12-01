using MoveVN.Application.Modules.Reporting.DTOs;

namespace MoveVN.Application.Modules.Owner.Analytics;

public interface IOwnerAnalyticsRepository
{
    Task<OwnerAnalyticsData> ReadAsync(long? ownerId, OwnerAnalyticsRequest request, ReportPeriod period, CancellationToken ct);
    Task<OwnerAnalyticsBreakdown> ReadBreakdownAsync(long ownerId, OwnerAnalyticsRequest request, ReportPeriod period, CancellationToken ct);
}
