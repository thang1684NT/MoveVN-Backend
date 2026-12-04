using System.Text.Json;
using MoveVN.Application.Modules.SystemConfigs.DTOs;
using MoveVN.Domain.Entities;

namespace MoveVN.Application.Modules.Bookings.Services;

public partial class BookingService
{
    // Internal worker entry point; never exposed as a customer approval endpoint.
    public async Task<bool> AutoConfirmInspectionAsync(long bookingId, string type, int expectedVersion, CancellationToken ct = default)
    {
        if (type is not ("CheckIn" or "CheckOut")) return false;
        var checkIn = type == "CheckIn";
        var enabledKey = checkIn ? SystemConfigKeys.CheckInReportAutoConfirmEnabled : SystemConfigKeys.CheckOutReportAutoConfirmEnabled;
        var hoursKey = checkIn ? SystemConfigKeys.CheckInReportAutoConfirmHours : SystemConfigKeys.CheckOutReportAutoConfirmHours;
        if (!await _systemConfigService.GetBoolAsync(enabledKey, false, ct)) return false;
        var hours = await _systemConfigService.GetIntAsync(hoursKey, 1, ct);
        if (hours is < 1 or > 720) return false;
        var applied = false;
        await _disputeRepository.ExecuteInTransactionAsync(async innerCt =>
        {
            var booking = await _repo.GetByIdAsync(bookingId, innerCt);
            if (booking is null || (checkIn ? booking.Status != "DepositPaid" : booking.Status is not ("Returning" or "InProgress"))) return;
            if (checkIn && await _repo.GetRestrictionAsync(booking, innerCt) != BookingRestriction.None) return;
            var report = await _repo.GetInspectionReportAsync(bookingId, type, innerCt);
            if (report is null || report.Version != expectedVersion || report.RequiresRevision) return;
            var revisions = await _repo.GetInspectionRevisionsAsync(report.Id, innerCt);
            var anchor = revisions.Select(r => r.CreatedAt).Append(report.CreatedAt).Max();
            if (anchor.AddHours(hours) > DateTime.UtcNow) return;
            if (await _disputeRepository.HasOpenDisputeForBookingAsync(bookingId, innerCt)) return;
            if (checkIn && !await _contractService.HasActiveContractAsync(bookingId, innerCt)) return;
            // Reuse booking revision concurrency and the existing handover/business guards.
            // This durable SQL audit is committed atomically with the booking transition.
            await _auditLogRepository.AddAsync(new AuditLog {
                ActorId = null, ActorRole = "System", Action = "Booking.Auto" + type + "Confirm",
                EntityType = nameof(Booking), EntityId = bookingId,
                OldValue = booking.Status,
                NewValue = JsonSerializer.Serialize(new { report.Id, report.Version, hours, anchor }),
                CreatedAt = DateTime.UtcNow
            }, innerCt);
            if (checkIn)
                await ApplyCheckInAsync(booking, report, null, true, null, innerCt);
            else
                await ConfirmCheckOutCoreAsync(bookingId, booking.CustomerId, "Wallet", innerCt, expectedVersion, automatic: true);
            await _repo.SaveChangesAsync(innerCt);
            applied = true;
        }, ct);
        if (applied)
        {
            var booking = (await _repo.GetByIdAsync(bookingId, ct))!;
            await NotifyUserAsync(booking.CustomerId, booking, "Hệ thống đã tự duyệt biên bản",
                $"{booking.BookingCode}: Biên bản {(checkIn ? "nhận xe" : "trả xe")} đã được hệ thống tự duyệt sau {hours} giờ chờ xác nhận. Xem chi tiết hoặc liên hệ hỗ trợ nếu có vấn đề.",
                "customer", $"/customer/bookings/{bookingId}", "InspectionAutoConfirmed", ct);
        }
        return applied;
    }
}
