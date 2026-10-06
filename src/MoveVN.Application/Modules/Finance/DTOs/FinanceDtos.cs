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
