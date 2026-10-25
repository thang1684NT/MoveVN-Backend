using System.IdentityModel.Tokens.Jwt;
using System.Security.Claims;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.SignalR;
using MoveVN.Application.Modules.Bookings.Interfaces;

namespace MoveVN.Api.Hubs;

/// <summary>
/// Hub realtime cho tính năng theo dõi GPS. Client (app/web chủ xe) gọi
/// Subscribe(bookingId) sau khi kết nối; server chỉ thêm vào group sau khi
/// xác nhận caller là khách thuê hoặc chủ xe của booking.
/// Sự kiện server → client: "gps.locationUpdated", "gps.statusChanged".
/// </summary>
[Authorize]
public class TrackingHub : Hub
{
    private readonly IBookingRepository _bookingRepository;

    public TrackingHub(IBookingRepository bookingRepository)
    {
        _bookingRepository = bookingRepository;
    }

    public async Task<bool> Subscribe(long bookingId)
    {
        var userId = GetUserId();
        if (userId is null)
        {
            return false;
        }

        var booking = await _bookingRepository.GetByIdAsync(bookingId);
        if (booking is null || (booking.CustomerId != userId && booking.OwnerId != userId))
        {
            return false;
        }

        await Groups.AddToGroupAsync(Context.ConnectionId, TrackingHubGroups.Booking(bookingId));
        return true;
    }

    public async Task Unsubscribe(long bookingId)
    {
        await Groups.RemoveFromGroupAsync(Context.ConnectionId, TrackingHubGroups.Booking(bookingId));
    }

    private long? GetUserId()
    {
        var userId = Context.User?.FindFirstValue(ClaimTypes.NameIdentifier)
            ?? Context.User?.FindFirstValue(JwtRegisteredClaimNames.Sub);
        return long.TryParse(userId, out var parsed) ? parsed : null;
    }
}

public static class TrackingHubGroups
{
    public static string Booking(long bookingId) => $"tracking:booking:{bookingId}";
}
