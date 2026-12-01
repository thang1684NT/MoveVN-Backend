using MoveVN.Application.Modules.Reporting.DTOs;

namespace MoveVN.Application.Modules.Owner.Analytics;

public interface IOwnerAnalyticsService
{
    Task<OwnerAnalyticsResponse> GetAsync(long ownerId, OwnerAnalyticsRequest request, CancellationToken ct = default);
    Task<OwnerAnalyticsBreakdown> GetBreakdownAsync(long ownerId, OwnerAnalyticsRequest request, CancellationToken ct = default);
    Task<byte[]> ExportAsync(long ownerId, OwnerAnalyticsRequest request, CancellationToken ct = default);
}
