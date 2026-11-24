using MoveVN.Application.Common.Exceptions;
using MoveVN.Application.Modules.Finance.DTOs;
using MoveVN.Application.Modules.Finance.Interfaces;
using MoveVN.Application.Modules.Payments.Services;
using MoveVN.Application.Modules.SystemConfigs.DTOs;
using MoveVN.Application.Modules.SystemConfigs.Interfaces;

namespace MoveVN.Application.Modules.Finance.Services;

public class FinanceService(
    IFinanceReadRepository repository,
    IPlatformWalletService? platformWalletService = null,
    ISystemConfigService? systemConfigService = null) : IFinanceService
{
    public static readonly string[] DetailKinds = ["fees", "held", "payouts", "transactions", "cancellations", "surcharges", "owner-earnings", "refunds"];

    // from/to là ngày lịch Việt Nam; ngày kết thúc được tính trọn ngày, UTC+7.
    private static (DateTime? From, DateTime? ToExclusive) Range(DateTime? from, DateTime? to)
    {
        if (from.HasValue && to.HasValue && from.Value.Date > to.Value.Date)
            throw new ValidationException(["Ngày bắt đầu phải trước hoặc bằng ngày kết thúc."]);
        if (from.HasValue && to.HasValue && (to.Value.Date - from.Value.Date).TotalDays > 3660)
            throw new ValidationException(["Khoảng báo cáo tối đa là 10 năm."]);
        return (from.HasValue ? DateTime.SpecifyKind(from.Value.Date.AddHours(-7), DateTimeKind.Utc) : null,
            to.HasValue ? DateTime.SpecifyKind(to.Value.Date.AddDays(1).AddHours(-7), DateTimeKind.Utc) : null);
    }

    public Task<FinanceOverviewResponse> GetOverviewAsync(DateTime? from = null, DateTime? to = null, CancellationToken ct = default)
    {
        var range = Range(from, to);
        return repository.GetOverviewAsync(range.From, range.ToExclusive, ct);
    }

    public Task<FinanceDetailResponse> GetDetailsAsync(FinanceDetailRequest request, CancellationToken ct = default)
    {
        request.Kind = (request.Kind ?? "fees").Trim().ToLowerInvariant();
        if (!DetailKinds.Contains(request.Kind)) throw new ValidationException(["Danh sách tài chính không hợp lệ."]);
        request.Page = Math.Max(1, request.Page);
        request.PageSize = Math.Clamp(request.PageSize, 1, 100);
        var range = Range(request.From, request.To);
        return repository.GetDetailsAsync(request, range.From, range.ToExclusive, ct);
    }

    public async Task<RevenueReportResponse> GetRevenueReportAsync(DateTime from, DateTime to, string granularity, CancellationToken ct = default)
    {
        var mode = (granularity ?? "day").Trim().ToLowerInvariant();
        if (!new[] { "day", "week", "month", "quarter", "year" }.Contains(mode)) mode = "day";
        var range = Range(from, to);
        var days = await repository.GetDailyRevenueAsync(range.From!.Value, range.ToExclusive!.Value, ct);
        var byBucket = days.GroupBy(d => BucketStart(d.Date, mode))
            .ToDictionary(g => g.Key, g => (
                Fee: g.Sum(d => d.PlatformFeeRevenue),
                Paid: g.Sum(d => d.WithdrawalsPaid),
                Planned: g.Sum(d => d.PlannedPlatformFeeRevenue)));
        var points = new List<RevenuePoint>();
        var cursor = BucketStart(from.Date, mode);
        var last = BucketStart(to.Date, mode);
        while (cursor <= last)
        {
            var total = byBucket.GetValueOrDefault(cursor);
            points.Add(new RevenuePoint {
                Period = cursor.ToString("yyyy-MM-dd"), Label = Label(cursor, mode),
                PlatformFeeRevenue = total.Fee, WithdrawalsPaid = total.Paid,
                PlannedPlatformFeeRevenue = total.Planned,
            });
            cursor = mode switch {
                "week" => cursor.AddDays(7), "month" => cursor.AddMonths(1),
                "quarter" => cursor.AddMonths(3), "year" => cursor.AddYears(1), _ => cursor.AddDays(1),
            };
        }
        return new RevenueReportResponse {
            Granularity = mode, From = from.Date, To = to.Date, Points = points,
            TotalPlatformFeeRevenue = points.Sum(p => p.PlatformFeeRevenue),
            TotalWithdrawalsPaid = points.Sum(p => p.WithdrawalsPaid),
        };
    }

    public async Task<FinanceAlertResponse> GetAlertsAsync(CancellationToken ct = default)
    {
        if (platformWalletService is null || systemConfigService is null)
            throw new ValidationException(["Dịch vụ cảnh báo tài chính chưa được cấu hình đầy đủ."]);

        var returningStuckHours = await systemConfigService.GetIntAsync(SystemConfigKeys.ReturningStuckHours, 24, ct);
        var scan = await repository.GetStuckDepositScanAsync(DateTime.UtcNow, Math.Max(1, returningStuckHours), ct);

        var platformWalletUserId = await platformWalletService.TryGetPlatformWalletUserIdAsync(ct);
        var alerts = new FinanceAlertResponse
        {
            PlatformWalletConfigured = platformWalletUserId.HasValue,
            PlatformWalletIssue = platformWalletUserId.HasValue ? null : "Chưa cấu hình ví nền tảng (biến môi trường PLATFORM_WALLET_USER_ID hoặc cấu hình platform_wallet_user_id). Phí nền tảng sẽ không ghi được cho tới khi cấu hình đúng.",
            CompletedMissingCheckoutCount = scan.CompletedMissingCheckoutCount,
            CompletedMissingCheckoutAmount = scan.CompletedMissingCheckoutAmount,
            InProgressOverdueCount = scan.InProgressOverdueCount,
            InProgressOverdueAmount = scan.InProgressOverdueAmount,
            ReturningStuckCount = scan.ReturningStuckCount,
            ReturningStuckAmount = scan.ReturningStuckAmount,
            PendingPlatformFeeCount = scan.PendingPlatformFeeCount,
        };

        if (!alerts.PlatformWalletConfigured) alerts.Messages.Add(alerts.PlatformWalletIssue!);
        if (alerts.CompletedMissingCheckoutCount > 0)
            alerts.Messages.Add($"{alerts.CompletedMissingCheckoutCount} booking hoàn tất nhưng thiếu biên bản check-out, cọc {alerts.CompletedMissingCheckoutAmount:N0}đ chưa quyết toán được.");
        if (alerts.InProgressOverdueCount > 0)
            alerts.Messages.Add($"{alerts.InProgressOverdueCount} booking đang thuê đã quá hạn trả xe, cọc {alerts.InProgressOverdueAmount:N0}đ đang bị giữ.");
        if (alerts.ReturningStuckCount > 0)
            alerts.Messages.Add($"{alerts.ReturningStuckCount} booking chờ xác nhận trả xe quá {returningStuckHours} giờ, cọc {alerts.ReturningStuckAmount:N0}đ đang bị giữ.");
        if (alerts.PendingPlatformFeeCount > 0)
            alerts.Messages.Add($"{alerts.PendingPlatformFeeCount} booking đã quyết toán nhưng chưa ghi được phí nền tảng; job đối soát sẽ thu lại.");

        return alerts;
    }

    private static DateTime BucketStart(DateTime date, string mode) => mode switch {
        "week" => date.AddDays(-(((int)date.DayOfWeek + 6) % 7)).Date,
        "month" => new DateTime(date.Year, date.Month, 1),
        "quarter" => new DateTime(date.Year, (date.Month - 1) / 3 * 3 + 1, 1),
        "year" => new DateTime(date.Year, 1, 1), _ => date.Date,
    };

    private static string Label(DateTime date, string mode) => mode switch {
        "week" => $"{date:dd/MM/yyyy} – {date.AddDays(6):dd/MM/yyyy}",
        "month" => date.ToString("MM/yyyy"), "quarter" => $"Quý {(date.Month - 1) / 3 + 1}/{date.Year}",
        "year" => date.ToString("yyyy"), _ => date.ToString("dd/MM/yyyy"),
    };
}
