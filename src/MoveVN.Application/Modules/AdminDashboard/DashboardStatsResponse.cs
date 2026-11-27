namespace MoveVN.Application.Modules.AdminDashboard;

public sealed class DashboardStatsResponse
{
    public int TotalCompletedBookings { get; init; }
    public decimal TotalRevenue { get; init; }
    public decimal TotalBookingValue { get; init; }
    public decimal TotalDeposit { get; init; }
    public decimal PendingWithdrawalAmount { get; init; }
    public int PendingWithdrawalCount { get; init; }
    public int TotalBookings { get; init; }
    public int PendingBookings { get; init; }
    public int ActiveBookings { get; init; }
    public int TodayBookings { get; init; }
    public decimal MonthlyRevenue { get; init; }
    public decimal MonthlyBookingValue { get; init; }
    public int TotalUsers { get; init; }
    public int ActiveUsers { get; init; }
    public int OnlineUsers { get; init; }
    public int TotalVehicles { get; init; }
    public int ApprovedVehicles { get; init; }
    public int PendingVehicles { get; init; }
    public int OpenDisputes { get; init; }
    public int TotalDisputes { get; init; }
    public decimal DisputeRate { get; init; }
    public int SupportTicketsOpen { get; init; }
    public int UnreadNotifications { get; init; }
    public List<DashboardStatusCount> BookingStatusBreakdown { get; init; } = [];
    public List<DashboardStatusCount> VehicleStatusBreakdown { get; init; } = [];
    public List<DashboardBookingTrend> BookingTrend { get; init; } = [];
    public List<DashboardRevenueTrend> RevenueTrend { get; init; } = [];
    public List<DashboardPromotionUsageTrend> PromotionUsageTrend { get; init; } = [];
    public List<DashboardRecentBooking> RecentBookings { get; init; } = [];
    public string? FromDate { get; init; }
    public string? ToDate { get; init; }
    public bool IsFiltered { get; init; }
}

public sealed record DashboardStatusCount(string Status, int Count);
public sealed record DashboardBookingTrend(string Date, int Count);
public sealed record DashboardRevenueTrend(string Month, decimal Revenue, decimal BookingValue);
public sealed record DashboardPromotionUsageTrend(
    string Period,
    string Granularity,
    int HeldUsageCount,
    int CompletedUsageCount,
    decimal CompletedDiscountAmount,
    decimal CompletedSystemAmount,
    decimal CompletedOwnerAmount);
public sealed record DashboardRecentBooking(long Id, string BookingCode, string Status,
    decimal DepositAmount, decimal PlatformFee, decimal TotalAmount, DateTime UpdatedAt);
