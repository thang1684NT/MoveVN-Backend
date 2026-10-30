using MoveVN.Application.Modules.GpsTracking.DTOs;

namespace MoveVN.Application.Modules.GpsTracking.Interfaces;

/// <summary>
/// Đẩy sự kiện tracking realtime tới nhóm SignalR "tracking:booking:{id}".
/// Tách interface để service ở Application không phụ thuộc SignalR (same pattern
/// as INotificationRealtimeDispatcher).
/// </summary>
public interface IGpsRealtimeDispatcher
{
    Task SendLocationUpdatedAsync(GpsLocationUpdatedPayload payload, CancellationToken cancellationToken = default);
    Task SendStatusChangedAsync(GpsStatusChangedPayload payload, CancellationToken cancellationToken = default);
}
