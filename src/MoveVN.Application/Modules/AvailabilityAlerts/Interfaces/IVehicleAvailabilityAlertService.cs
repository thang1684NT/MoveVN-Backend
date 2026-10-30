using MoveVN.Application.Common.Models;
using MoveVN.Application.Modules.AvailabilityAlerts.DTOs;

namespace MoveVN.Application.Modules.AvailabilityAlerts.Interfaces;

public interface IVehicleAvailabilityAlertService
{
    Task<PagedResult<AvailabilityAlertResponse>> ListAsync(long userId, long? vehicleId,
        int page, int pageSize, CancellationToken ct);
    Task<AvailabilityAlertRegistrationResponse> RegisterAsync(long userId, long vehicleId,
        DateTime start, DateTime end, CancellationToken ct);
    Task<bool> CancelAsync(long userId, long id, CancellationToken ct);
    Task ScanAsync(CancellationToken ct);
}
