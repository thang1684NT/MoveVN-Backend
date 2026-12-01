using MoveVN.Application.Common.Exceptions;
using MoveVN.Application.Common.Helpers;
using MoveVN.Application.Modules.Bookings.Interfaces;
using MoveVN.Domain.Entities;

namespace MoveVN.Application.Modules.Bookings.Services;

public static class BookingReturnRules
{
    public static async Task<bool> HasLatePickupRiskAsync(IBookingRepository repo, Booking next, DateTime now, CancellationToken ct)
    {
        var delaying = await FindDelayingPreviousAsync(repo, next, ct);
        // An ongoing trip is normal until its return deadline has actually passed.
        return delaying is not null && (delaying.Value.ActualReturnAt.HasValue || delaying.Value.Previous.EndDate < now);
    }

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
        return await FindDelayingPreviousAsync(repo, next, ct) is not null;
    }

    // Chuyến trước gây chậm giờ nhận của `next`, không có ràng buộc về `now`:
    // - vẫn đang giữ xe (InProgress/Returning, chưa có biên bản CheckOut) → ActualReturnAt = null;
    // - đã trả nhưng muộn tới mức ReadyAt > StartDate của `next` → ActualReturnAt = thời điểm trả thực tế.
    // Khi nhiều chuyến cùng gây chậm (chuỗi A → B1 → B), chọn chuyến gần `next` nhất:
    // chuyến gần nhất chính là chuyến chặn thực tế, và nếu nó chưa trả thì việc bù giờ
    // được để cho biên bản CheckOut của nó (bù theo chuỗi), tránh bù sớm theo chuyến xa hơn.
    public static async Task<(Booking Previous, DateTime? ActualReturnAt)?> FindDelayingPreviousAsync(
        IBookingRepository repo, Booking next, CancellationToken ct)
    {
        var previousBookings = await repo.FindAsync(b => b.VehicleId == next.VehicleId && b.Id != next.Id
            && b.StartDate < next.StartDate && (b.Status == "InProgress" || b.Status == "Returning"
                || b.Status == "Returned" || b.Status == "Completed"), ct);
        (Booking Previous, DateTime? ActualReturnAt)? delaying = null;
        foreach (var previous in previousBookings)
        {
            DateTime? actualReturnAt = null;
            var report = await repo.GetInspectionReportAsync(previous.Id, "CheckOut", ct);
            if (report is null && previous.Status is "InProgress" or "Returning")
            {
                actualReturnAt = null;
            }
            else if (report is not null
                && RentalAvailabilityRules.ReadyAt(report.ActualReturnAt ?? report.CreatedAt) > next.StartDate)
            {
                actualReturnAt = report.ActualReturnAt ?? report.CreatedAt;
            }
            else
            {
                continue;
            }

            if (delaying is null || previous.StartDate > delaying.Value.Previous.StartDate)
                delaying = (previous, actualReturnAt);
        }
        return delaying;
    }

    // True while the previous trip still physically holds the vehicle (no checkout report yet).
    // Dùng để giữ booking đã "chấp nhận chờ" khỏi bị job auto-cancel hủy trước khi xe về.
    public static async Task<bool> IsVehicleStillHeldByPreviousAsync(IBookingRepository repo, Booking next, CancellationToken ct)
    {
        var previousBookings = await repo.FindAsync(b => b.VehicleId == next.VehicleId && b.Id != next.Id
            && b.StartDate < next.StartDate && (b.Status == "InProgress" || b.Status == "Returning"), ct);
        foreach (var previous in previousBookings)
            if (await repo.GetInspectionReportAsync(previous.Id, "CheckOut", ct) is null)
                return true;
        return false;
    }
}
