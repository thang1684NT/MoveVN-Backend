using MoveVN.Application.Modules.Finance.DTOs;

namespace MoveVN.Application.Modules.Finance.Interfaces;

public interface IFinanceReadRepository
{
    Task<FinanceOverviewResponse> GetOverviewAsync(DateTime? fromUtc, DateTime? toExclusiveUtc, CancellationToken ct);
    Task<List<RevenueDailyTotal>> GetDailyRevenueAsync(DateTime fromUtc, DateTime toExclusiveUtc, CancellationToken ct);
    Task<FinanceDetailResponse> GetDetailsAsync(FinanceDetailRequest request, DateTime? fromUtc, DateTime? toExclusiveUtc, CancellationToken ct);

    /// <summary>Quét cọc bị kẹt + cấu hình ví nền tảng để cảnh báo admin/staff.</summary>
    Task<FinanceAlertScan> GetStuckDepositScanAsync(DateTime now, int returningStuckHours, CancellationToken ct);
}

/// <summary>Kết quả quét thô từ DB cho cảnh báo tài chính.</summary>
public record FinanceAlertScan(
    int CompletedMissingCheckoutCount,
    decimal CompletedMissingCheckoutAmount,
    int InProgressOverdueCount,
    decimal InProgressOverdueAmount,
    int ReturningStuckCount,
    decimal ReturningStuckAmount,
    int PendingPlatformFeeCount);
