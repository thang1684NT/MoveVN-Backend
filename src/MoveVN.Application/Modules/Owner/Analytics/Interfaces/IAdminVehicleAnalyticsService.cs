using MoveVN.Application.Modules.Reporting.DTOs;

namespace MoveVN.Application.Modules.Owner.Analytics;

public interface IAdminVehicleAnalyticsService
{
    Task<OwnerAnalyticsResponse> GetAsync(OwnerAnalyticsRequest request, CancellationToken ct = default);
    Task<byte[]> ExportAsync(OwnerAnalyticsRequest request, CancellationToken ct = default);
}
