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
}

public record RevenueDailyTotal(DateTime Date, decimal PlatformFeeRevenue, decimal WithdrawalsPaid);

public class RevenuePoint
{
    public string Period { get; set; } = string.Empty;
    public string Label { get; set; } = string.Empty;
    public decimal PlatformFeeRevenue { get; set; }
    public decimal WithdrawalsPaid { get; set; }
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
