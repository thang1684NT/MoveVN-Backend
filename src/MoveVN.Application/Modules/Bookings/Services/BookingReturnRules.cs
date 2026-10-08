using MoveVN.Application.Common.Exceptions;
using MoveVN.Application.Common.Helpers;
using MoveVN.Application.Modules.Bookings.Interfaces;
using MoveVN.Domain.Entities;

namespace MoveVN.Application.Modules.Bookings.Services;

public static class BookingReturnRules
{
    public static async Task EnsureVehicleReturnedAsync(IBookingRepository repo, Booking next, CancellationToken ct)
    {
        var active = await repo.FindAsync(b => b.VehicleId == next.VehicleId && b.Id != next.Id
            && (b.Status == "InProgress" || b.Status == "Returning"), ct);
        foreach (var previous in active)
            if (!await repo.HasInspectionReportAsync(previous.Id, "CheckOut", ct))
                throw new ValidationException(["Xe chưa được bàn giao lại từ chuyến trước. Không thể xác nhận giao xe; vui lòng liên hệ hỗ trợ."]);
        var now = DateTime.UtcNow;
        if (await repo.HasCommittedOverlapAsync(next.VehicleId, now, now.AddSeconds(1), next.Id, ct))
            throw new ValidationException(["Xe đang trong thời gian chuẩn bị 60 phút hoặc đang thuộc chuyến khác. Chưa thể bàn giao xe."]);
    }

    // Include historical returns: a late return must not turn into customer no-show
    // merely because the previous renter finally returned before the cancellation job ran.
    public static async Task<bool> WasPickupDelayedAsync(IBookingRepository repo, Booking next, DateTime now, CancellationToken ct)
    {
        if (next.StartDate > now) return false;
        var previousBookings = await repo.FindAsync(b => b.VehicleId == next.VehicleId && b.Id != next.Id
            && b.StartDate < next.StartDate && (b.Status == "InProgress" || b.Status == "Returning"
                || b.Status == "Returned" || b.Status == "Completed"), ct);
        foreach (var previous in previousBookings)
        {
            var report = await repo.GetInspectionReportAsync(previous.Id, "CheckOut", ct);
            if (report is null && previous.Status is "InProgress" or "Returning") return true;
            if (report is not null && RentalAvailabilityRules.ReadyAt(report.ActualReturnAt ?? report.CreatedAt) > next.StartDate) return true;
        }
        return false;
    }
}
