using System.Text.Json;
using Microsoft.Extensions.Logging;
using MoveVN.Application.Common.Helpers;
using MoveVN.Application.Modules.Bookings.Interfaces;
using MoveVN.Application.Modules.Notifications.DTOs;
using MoveVN.Application.Modules.Notifications.Interfaces;
using MoveVN.Application.Modules.Promotions.Interfaces;
using MoveVN.Application.Modules.SystemConfigs.DTOs;
using MoveVN.Application.Modules.SystemConfigs.Interfaces;
using MoveVN.Domain.Entities;

namespace MoveVN.Application.Modules.Bookings.Services;

public sealed record LatePickupCompensationResult(
    Booking Next,
    decimal Hours,
    decimal Amount,
    decimal LateFee);

/// <summary>
/// Gói B cho tình huống chuyến trước trả xe muộn:
/// 1. Bù giờ tự động: khách B đã "chấp nhận chờ" được kéo dài EndDate đúng bằng số giờ trễ
///    (giới hạn không đè lên chuyến kế tiếp). Giá trị bù giờ lấy từ phí trả muộn của A —
///    chủ xe giữ nguyên phí trả muộn của A, đổi lại B được thuê số giờ bù miễn phí.
/// 2. Voucher đặt lại: booking bị hủy do xe chuyến trước trả muộn (CancellationSource
///    "PreviousBookingLateReturn") được cấp voucher giảm giá, chi phí chia đôi giữa
///    nền tảng và chủ xe (WhoBears=Shared, OwnerBearsPercent=50). Voucher SHARED chỉ
///    dùng được khi SponsorSystemSharedEnabled bật — cổng SponsorVoucherGate giữ
///    nguyên vai trò bảo vệ ngân sách sàn.
/// </summary>
public static class LateReturnCompensation
{
    /// <summary>
    /// Kéo dài EndDate của booking kế tiếp đã chấp nhận chờ, đúng bằng số giờ trễ
    /// (làm tròn lên theo giờ). Chạy trong transaction tạo biên bản check-out của
    /// chuyến trước. Trả về null khi không có booking nào cần bù.
    /// </summary>
    public static async Task<LatePickupCompensationResult?> ApplyLatePickupHoursAsync(
        IBookingRepository repo,
        ISystemConfigService config,
        Booking previous,
        DateTime actualReturnAt,
        CancellationToken ct)
    {
        var readyAt = RentalAvailabilityRules.ReadyAt(actualReturnAt);
        var next = (await repo.FindAsync(b => b.VehicleId == previous.VehicleId && b.Id != previous.Id
            && b.StartDate > previous.StartDate && b.StartDate < readyAt
            && (b.Status == "Approved" || b.Status == "DepositPaid")
            && b.LatePickupAcceptedAt != null && b.LatePickupCompensatedAt == null, ct))
            .OrderBy(b => b.StartDate)
            .FirstOrDefault();
        if (next is null) return null;

        var delay = readyAt - next.StartDate;
        var graceMinutes = Math.Max(0, await config.GetIntAsync(SystemConfigKeys.LateReturnCompensationGraceMinutes, 10, ct));
        var effectiveDelay = delay - TimeSpan.FromMinutes(graceMinutes);
        if (effectiveDelay <= TimeSpan.Zero) return null;
        var hours = (decimal)Math.Ceiling(effectiveDelay.TotalHours);
        if (hours < 1m) return null;

        // Không đẩy giờ trả đè lên chuyến kế tiếp: chừa 60 phút chuẩn bị xe. Dùng
        // BlockingStatuses (gồm cả Pending/Approved) vì booking chờ duyệt vẫn có thể
        // được chấp nhận và commit lịch — chỉ trừ trạng thái đã Rejected/Cancelled.
        var following = (await repo.FindAsync(b => b.VehicleId == next.VehicleId && b.Id != next.Id
            && b.StartDate > next.StartDate && RentalAvailabilityRules.BlockingStatuses.Contains(b.Status), ct))
            .OrderBy(b => b.StartDate)
            .FirstOrDefault();
        if (following is not null)
        {
            var maxHours = (following.StartDate.AddMinutes(-RentalAvailabilityRules.TurnaroundMinutes) - next.EndDate).TotalHours;
            hours = Math.Min(hours, Math.Floor((decimal)Math.Max(maxHours, 0d)));
        }
        if (hours < 1m)
        {
            await repo.AddStatusHistoryAsync(new BookingStatusHistory
            {
                BookingId = next.Id,
                FromStatus = next.Status,
                ToStatus = next.Status,
                ChangedBy = null,
                Note = $"Chuyến trước trả muộn {delay.TotalHours:0.#} giờ nhưng không thể bù giờ: " +
                       $"chuyến kế tiếp chiếm lịch (không còn giờ trống trước thời điểm chuẩn bị xe).",
                CreatedAt = DateTime.UtcNow,
            }, ct);
            return null;
        }

        var rentalHours = Math.Max((next.EndDate - next.StartDate).TotalHours, 1d);
        var perHourValue = next.TotalAmount / (decimal)rentalHours;
        var amount = Math.Round(perHourValue * hours, 0);

        // Nguồn bù: phí trả muộn chuyến trước đang chờ khách A xác nhận. Chủ xe giữ nguyên
        // khoản phí này; số giờ B được thuê miễn phí chính là phần phí bù lại cho chủ xe.
        var lateFee = (await repo.GetSurchargesAsync(previous.Id, ct))
            .Where(f => f.FeeType == "LateReturn" && f.Status == "PendingConfirmation")
            .Sum(f => f.Amount);

        var oldEndDate = next.EndDate;
        next.EndDate = next.EndDate.AddHours((double)hours);
        next.LatePickupCompensationHours = hours;
        next.LatePickupCompensationAmount = amount;
        next.LatePickupCompensatedAt = DateTime.UtcNow;
        next.UpdatedAt = DateTime.UtcNow;
        repo.Update(next);

        await repo.AddStatusHistoryAsync(new BookingStatusHistory
        {
            BookingId = next.Id,
            FromStatus = next.Status,
            ToStatus = next.Status,
            ChangedBy = null,
            Note = $"Bù giờ tự động +{hours:0.#} giờ do chuyến trước trả muộn: EndDate {MoveVN.Application.Common.VietnamTime.ToVietnam(oldEndDate):dd/MM/yyyy HH:mm:ss} → {MoveVN.Application.Common.VietnamTime.ToVietnam(next.EndDate):dd/MM/yyyy HH:mm:ss}. " +
                   $"Giá trị bù {amount:N0}đ lấy từ phí trả muộn của chuyến trước ({lateFee:N0}đ).",
            CreatedAt = DateTime.UtcNow,
        }, ct);

        return new LatePickupCompensationResult(next, hours, amount, lateFee);
    }

    /// <summary>
    /// Cấp voucher đặt lại cho khách khi booking bị hủy do xe chuyến trước trả muộn.
    /// Mã voucher sinh từ BookingCode nên chạy lại (job retry, hai đường hủy) không tạo trùng.
    /// Không bao giờ ném exception ra ngoài — voucher không được làm hỏng luồng hủy booking.
    /// </summary>
    public static async Task TryIssueRebookVoucherAsync(
        IPromotionRepository promoRepo,
        ISystemConfigService config,
        INotificationService notificationService,
        ILogger logger,
        Booking booking,
        DateTime now,
        CancellationToken ct)
    {
        try
        {
            var code = $"LRTN-{booking.BookingCode}";
            if (code.Length > 50) code = $"LRTN-{booking.Id}";
            if (await promoRepo.GetByCodeAsync(code, ct) is not null) return;

            var monthlyLimit = await config.GetIntAsync(SystemConfigKeys.LateReturnVoucherMonthlyLimitPerCustomer, 2, ct);
            if (monthlyLimit > 0)
            {
                var monthStart = new DateTime(now.Year, now.Month, 1, 0, 0, 0, DateTimeKind.Utc);
                if (await promoRepo.CountLrtnForCustomerSinceAsync(booking.CustomerId, monthStart, ct) >= monthlyLimit)
                {
                    logger.LogWarning(
                        "Không cấp voucher bù trừ cho booking {BookingId}: khách {CustomerId} đã đạt hạn mức {Limit} voucher/tháng.",
                        booking.Id, booking.CustomerId, monthlyLimit);
                    return;
                }
            }

            var capPercent = await config.GetDecimalAsync(SystemConfigKeys.LateReturnVoucherCapPercent, 30m, ct);
            var validityDays = await config.GetIntAsync(SystemConfigKeys.LateReturnVoucherValidityDays, 30, ct);

            var delayHours = Math.Max(Math.Ceiling((now - booking.StartDate).TotalHours), 1d);
            var rentalHours = Math.Max((booking.EndDate - booking.StartDate).TotalHours, 1d);
            var perHourValue = booking.TotalAmount / (decimal)rentalHours;
            var cap = booking.TotalAmount * Math.Clamp(capPercent, 0m, 100m) / 100m;
            // Sàn 10k không được vượt trần % giá trị đơn: khi trần < 10k thì sàn hạ xuống
            // đúng bằng trần, voucher không bao giờ lớn hơn phần trăm đã chốt của đơn thuê.
            var floor = Math.Min(10_000m, cap);
            var value = Math.Round(Math.Min(Math.Max((decimal)delayHours * perHourValue, floor), cap), 0);
            if (value <= 0m)
            {
                logger.LogWarning(
                    "Không cấp voucher bù trừ cho booking {BookingId}: trần voucher theo cấu hình bằng 0.",
                    booking.Id);
                return;
            }

            await promoRepo.AddAsync(new Promotion
            {
                Code = code,
                Name = "Voucher bù trừ chuyến xe trả muộn",
                Description = $"Bồi thường khi booking {booking.BookingCode} bị ảnh hưởng bởi chuyến trước trả muộn. Giảm {value:N0}đ cho lần đặt xe tiếp theo; chi phí chia đôi giữa nền tảng và chủ xe.",
                DiscountType = "Fixed",
                DiscountValue = value,
                MaxDiscountAmount = value,
                VehicleType = "All",
                WhoBears = "Shared",
                OwnerBearsPercent = 50m,
                OwnerId = booking.OwnerId,
                CustomerId = booking.CustomerId,
                StartAt = now,
                EndAt = now.AddDays(Math.Max(1, validityDays)),
                MaxUsageCount = 1,
                IsActive = true,
                ApprovalStatus = "Approved",
                CreatedByRole = "System",
                CreatedAt = now,
                UpdatedAt = now,
            }, ct);
            await promoRepo.SaveChangesAsync(ct);

            if (!await config.GetBoolAsync(SystemConfigKeys.SponsorSystemSharedEnabled, false, ct))
            {
                logger.LogWarning(
                    "Voucher bù trừ {Code} cho booking {BookingId} đã cấp nhưng SponsorSystemSharedEnabled đang tắt; khách chưa dùng được cho tới khi bật cờ tài trợ.",
                    code, booking.Id);
            }

            await notificationService.CreateAsync(new CreateNotificationRequest
            {
                UserId = booking.CustomerId,
                Type = "Booking",
                Title = "Voucher bù trừ chuyến xe trả muộn",
                Body = $"{booking.BookingCode}: Tặng bạn mã {code} giảm {value:N0}đ cho lần đặt xe tiếp theo (hiệu lực {validityDays} ngày).",
                DataJson = JsonSerializer.Serialize(new
                {
                    bookingId = booking.Id,
                    bookingCode = booking.BookingCode,
                    vehicleId = booking.VehicleId,
                    voucherCode = code,
                    voucherValue = value,
                    roleTarget = "customer",
                    targetPath = "/customer/promotions",
                    action = "LateReturnVoucher"
                }),
                Channel = "InApp",
                DeduplicationKey = $"booking:{booking.Id}:late-return-voucher:{booking.CustomerId}"
            }, ct);
        }
        catch (OperationCanceledException) when (ct.IsCancellationRequested)
        {
            throw;
        }
        catch (Exception exception)
        {
            logger.LogError(exception,
                "Không cấp được voucher bù trừ cho booking {BookingId} ({BookingCode}).",
                booking.Id, booking.BookingCode);
        }
    }
}
