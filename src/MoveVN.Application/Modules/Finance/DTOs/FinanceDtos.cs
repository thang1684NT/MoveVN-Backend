namespace MoveVN.Application.Modules.Finance.DTOs;

public class FinanceOverviewResponse
{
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
