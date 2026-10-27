using MoveVN.Application.Common.Models;
using MoveVN.Application.Modules.AvailabilityAlerts.DTOs;
using MoveVN.Domain.Entities;

namespace MoveVN.Application.Modules.AvailabilityAlerts.Interfaces;

public interface IVehicleAvailabilityAlertRepository
{
    Task<PagedResult<AvailabilityAlertResponse>> GetPagedAsync(long userId, long? vehicleId,
        int page, int pageSize, CancellationToken ct);
    Task<Vehicle?> GetVehicleAsync(long vehicleId, CancellationToken ct);
    Task<bool> IsUserActiveAsync(long userId, CancellationToken ct);
    Task<VehicleAvailabilityAlert?> FindActiveAsync(long userId, long vehicleId,
        DateTime start, DateTime end, CancellationToken ct);
    Task<bool> HasBlockingBookingAsync(long userId, long vehicleId,
        DateTime start, DateTime end, CancellationToken ct);
    Task<bool> IsVehicleUnavailableAsync(long vehicleId, DateTime start, DateTime end, CancellationToken ct);

    // Called within the unit-of-work transaction. The per-user lock serializes registrations.
    Task LockUserAsync(long userId, CancellationToken ct);
    Task<int> CountActiveAsync(long userId, DateTime now, CancellationToken ct);
    Task<VehicleAvailabilityAlert> InsertActiveAsync(long userId, long vehicleId,
        DateTime start, DateTime end, DateTime now, CancellationToken ct);
    Task<bool> CancelOwnedAsync(long userId, long id, DateTime now, CancellationToken ct);

    // Returned records are tracked and locked until the unit-of-work transaction completes.
    Task<List<VehicleAvailabilityAlert>> GetActiveBatchForUpdateAsync(long afterId, int batchSize, CancellationToken ct);
    void AddNotification(Notification notification);
    Task<int> CountUnreadNotificationsAsync(long userId, CancellationToken ct);
    void ClearTracking();
}
