using System.Text.Json;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Logging;
using MoveVN.Application.Modules.Notifications.DTOs;
using MoveVN.Application.Modules.Notifications.Interfaces;
using MoveVN.Domain.Entities;

namespace MoveVN.Application.Modules.Bookings.Services;

public static class BookingModerationNotifications
{
    public static IQueryable<Booking> AffectedVehicleBookings(IQueryable<Booking> bookings, long vehicleId)
        => bookings.Where(b => b.VehicleId == vehicleId &&
            (b.Status == "Pending" || b.Status == "Approved" || b.Status == "DepositPaid"
                || b.Status == "Confirmed" || b.Status == "InProgress" || b.Status == "Returning"));

    public static CreateNotificationRequest ForRestriction(Booking booking, BookingRestriction restriction, string role)
    {
        if (!booking.BeforeHandover())
            return Create(booking, role, $"restriction:{restriction}", "Hỗ trợ trả xe",
                "Chuyến đang diễn ra cần hỗ trợ bàn giao. Vui lòng phối hợp với nhân viên để trả xe.");

        var message = restriction.Message() ?? string.Empty;
        if (restriction.AllowsFullRefund())
            message += " Khách có thể hủy miễn phí và nhận lại toàn bộ tiền đã giữ.";
        return Create(booking, role, $"restriction:{restriction}", "Tạm dừng giao xe", message);
    }

    public static async Task NotifyVehicleCustomersAsync(IQueryable<Booking> bookings, long vehicleId,
        bool restricted, INotificationService notifications, ILogger? logger, CancellationToken ct)
    {
        try
        {
            var affected = AffectedVehicleBookings(bookings, vehicleId);
            if (!restricted)
            {
                var now = DateTime.UtcNow;
                affected = affected.Where(b => b.StartDate > now &&
                    (b.Status == "Pending" || b.Status == "Approved" || b.Status == "DepositPaid" || b.Status == "Confirmed"));
            }

            foreach (var booking in await affected.ToListAsync(ct))
            {
                var request = restricted ? ForRestriction(booking, BookingRestriction.Vehicle, "customer")
                    : Create(booking, "customer", "vehicle-hidden", "Xe của đơn đã ẩn khỏi tìm kiếm",
                        "Chủ xe đã ẩn tin và dừng nhận đơn mới. Bạn vẫn có thể xem và thực hiện đơn đã đặt theo lịch nếu đủ điều kiện.");
                await notifications.CreateAsync(request, ct);
            }
        }
        catch (Exception ex) when (ex is not OperationCanceledException)
        {
            logger?.LogWarning(ex, "Could not notify customers of vehicle {VehicleId} visibility change.", vehicleId);
        }
    }

    private static CreateNotificationRequest Create(Booking booking, string role, string kind, string title, string message)
        => new()
        {
            UserId = role == "owner" ? booking.OwnerId : booking.CustomerId,
            Type = "Booking",
            Title = title,
            Body = $"{booking.BookingCode}: {message}",
            Channel = "InApp",
            DataJson = JsonSerializer.Serialize(new { bookingId = booking.Id, roleTarget = role,
                targetPath = $"/{role}/bookings/{booking.Id}" }),
            DeduplicationKey = $"booking:{booking.Id}:{kind}:{role}"
        };
}
