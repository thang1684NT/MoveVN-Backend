namespace MoveVN.Application.Modules.Finance.DTOs;

public class FinanceOverviewResponse
{
    public decimal CancellationFeeRevenue { get; set; }
    public decimal OwnerEarnings { get; set; }
    public decimal RefundsPaid { get; set; }
    public int CancellationCount { get; set; }
    public decimal AllHeldAmount { get; set; }
    /// <summary>Tiền hệ thống: tổng phí nền tảng đã thu.</summary>
    public decimal SystemRevenue { get; set; }
    /// <summary>Tiền hệ thống tạm giữ: tổng escrow đang Held.</summary>
    public decimal HeldAmount { get; set; }
    public int HeldCount { get; set; }
    /// <summary>Tiền chi: tổng rút tiền đã hoàn tất.</summary>
    public decimal PaidOutAmount { get; set; }
    /// <summary>Tổng giao dịch ví (số lượng + tổng tiền luân chuyển).</summary>
    public int TransactionCount { get; set; }
    public decimal TransactionVolume { get; set; }
    /// <summary>Đối soát escrow vật lý: đã giải ngân / đã hoàn-hủy / rút đang treo.</summary>
    public decimal ReleasedAmount { get; set; }
    public int ReleasedCount { get; set; }
    public decimal RefundedAmount { get; set; }
    public int RefundedCount { get; set; }
    public decimal PendingWithdrawalAmount { get; set; }
    public int PendingWithdrawalCount { get; set; }
    /// <summary>Dự kiến thu: tổng phí nền tảng sẽ trích từ các cọc đang Held khi giải ngân (min(phí, cọc)).</summary>
    public decimal PlannedPlatformFeeAmount { get; set; }
    /// <summary>Dự kiến chi: phần cọc đang Held sẽ về ví chủ xe khi giải ngân (cọc − phí).</summary>
    public decimal PlannedOwnerAmount { get; set; }
    /// <summary>Công thức đối soát: số dư PayOS merchant kỳ vọng ≈ HeldAmount + PendingWithdrawalAmount + tồn ví user (kiểm tra tay với PayOS dashboard).</summary>
    public string ReconciliationNote { get; set; } = string.Empty;
}

public class FinanceDetailRequest
{
    public string Kind { get; set; } = "fees";
    public DateTime? From { get; set; }
    public DateTime? To { get; set; }
    public int Page { get; set; } = 1;
    public int PageSize { get; set; } = 20;
    public string? Keyword { get; set; }
    public string? TransactionType { get; set; }
}

public class FinanceEntryResponse
{
    public long Id { get; set; }
    public DateTime OccurredAt { get; set; }
    public string Status { get; set; } = string.Empty;
    public string? TransactionType { get; set; }
    public string? Source { get; set; }
    public long? BookingId { get; set; }
    public string? BookingCode { get; set; }
    public long? WalletId { get; set; }
    public long? WithdrawalId { get; set; }
    public long? UserId { get; set; }
    public string? UserName { get; set; }
    public long? OwnerId { get; set; }
    public string? OwnerName { get; set; }
    public long? CustomerId { get; set; }
    public string? CustomerName { get; set; }
    public decimal Amount { get; set; }
    public decimal PlatformFee { get; set; }
    public decimal OwnerAmount { get; set; }
    public decimal RefundAmount { get; set; }
    public string? Note { get; set; }
    /// <summary>Chỉ dòng held: trạng thái booking để biết đã hoàn tất chưa.</summary>
    public string? BookingStatus { get; set; }
    /// <summary>Chỉ dòng held: ngày trả xe dự kiến (mốc ước tính khi chưa hoàn tất).</summary>
    public DateTime? BookingEndDate { get; set; }
    /// <summary>Chỉ dòng held: mốc bắt đầu giữ 48h = CompletedAt ?? biên bản check-out.</summary>
    public DateTime? EscrowHoldBaseAt { get; set; }
    /// <summary>Chỉ dòng held: đã có biên bản check-out chưa (thiếu thì không quyết toán tự động được).</summary>
    public bool HasCheckOutReport { get; set; }
}

public class FinanceDetailResponse
{
    public string Kind { get; set; } = string.Empty;
    public List<FinanceEntryResponse> Items { get; set; } = [];
    public int TotalCount { get; set; }
    public int Page { get; set; }
    public int PageSize { get; set; }
    public decimal TotalAmount { get; set; }
    public decimal TotalPlatformFee { get; set; }
    public decimal TotalOwnerAmount { get; set; }
    public decimal TotalRefundAmount { get; set; }
    /// <summary>Chỉ dòng surcharges: tổng phụ thu đã thu (Charged + PaidExternal).</summary>
    public decimal TotalPaidAmount { get; set; }
    /// <summary>Chỉ dòng surcharges: tổng phụ thu chờ xác nhận (ExternalPending + PendingConfirmation).</summary>
    public decimal TotalPendingAmount { get; set; }
    /// <summary>Chỉ dòng surcharges: tổng phụ thu còn nợ (Unpaid).</summary>
    public decimal TotalOutstandingAmount { get; set; }
}

public record RevenueDailyTotal(DateTime Date, decimal PlatformFeeRevenue, decimal WithdrawalsPaid, decimal PlannedPlatformFeeRevenue);

public class RevenuePoint
{
    public string Period { get; set; } = string.Empty;
    public string Label { get; set; } = string.Empty;
    public decimal PlatformFeeRevenue { get; set; }
    public decimal WithdrawalsPaid { get; set; }
    /// <summary>Phí nền tảng dự kiến thu từ cọc đang giữ (chưa giải ngân), theo ngày giữ cọc.</summary>
    public decimal PlannedPlatformFeeRevenue { get; set; }
}

public class RevenueReportResponse
{
    public string Granularity { get; set; } = "day";
    public DateTime From { get; set; }
    public DateTime To { get; set; }
    public List<RevenuePoint> Points { get; set; } = [];
    public decimal TotalPlatformFeeRevenue { get; set; }
    public decimal TotalWithdrawalsPaid { get; set; }
}

/// <summary>
/// Cảnh báo tài chính cần người xử lý: ví nền tảng cấu hình sai, cọc bị kẹt vô thời hạn.
/// Read-only để admin/staff biết mà đối soát tay, không tự chuyển tiền.
/// </summary>
public class FinanceAlertResponse
{
    /// <summary>Ví nền tảng có xác định được chủ sở hữu hợp lệ không (phí nền tảng ghi được không).</summary>
    public bool PlatformWalletConfigured { get; set; }
    /// <summary>Lý do ví nền tảng chưa cấu hình được (nếu có).</summary>
    public string? PlatformWalletIssue { get; set; }

    /// <summary>Booking Completed + escrow Held nhưng thiếu biên bản check-out (không thể quyết toán tự động).</summary>
    public int CompletedMissingCheckoutCount { get; set; }
    public decimal CompletedMissingCheckoutAmount { get; set; }

    /// <summary>Booking InProgress quá hạn trả xe chưa có biên bản check-out (cọc kẹt).</summary>
    public int InProgressOverdueCount { get; set; }
    public decimal InProgressOverdueAmount { get; set; }

    /// <summary>Booking Returning kẹt chờ xác nhận quá ngưỡng (cọc kẹt).</summary>
    public int ReturningStuckCount { get; set; }
    public decimal ReturningStuckAmount { get; set; }

    /// <summary>Escrow đã quyết toán nhưng phí nền tảng chưa ghi vào ví sàn (job đối soát còn nợ).</summary>
    public int PendingPlatformFeeCount { get; set; }

    public List<string> Messages { get; set; } = [];
}
