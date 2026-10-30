using Microsoft.AspNetCore.SignalR;
using MoveVN.Api.Hubs;
using MoveVN.Application.Modules.GpsTracking.DTOs;
using MoveVN.Application.Modules.GpsTracking.Interfaces;

namespace MoveVN.Api.Services;

public class SignalRGpsRealtimeDispatcher : IGpsRealtimeDispatcher
{
    private readonly IHubContext<TrackingHub> _hubContext;

    public SignalRGpsRealtimeDispatcher(IHubContext<TrackingHub> hubContext)
    {
        _hubContext = hubContext;
    }

    public async Task SendLocationUpdatedAsync(GpsLocationUpdatedPayload payload, CancellationToken cancellationToken = default)
    {
        await _hubContext.Clients
            .Group(TrackingHubGroups.Booking(payload.BookingId))
            .SendAsync("gps.locationUpdated", payload, cancellationToken);
    }

    public async Task SendStatusChangedAsync(GpsStatusChangedPayload payload, CancellationToken cancellationToken = default)
    {
        await _hubContext.Clients
            .Group(TrackingHubGroups.Booking(payload.BookingId))
            .SendAsync("gps.statusChanged", payload, cancellationToken);
    }
}
