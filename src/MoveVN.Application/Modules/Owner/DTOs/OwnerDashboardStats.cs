namespace MoveVN.Application.Modules.Owner.DTOs;

public sealed class OwnerDashboardStats
{
    // Legacy contract: completed trip value, not wallet income or profit.
    public decimal TotalRevenue { get; init; }
    public int TotalBookings { get; init; }
    public int CompletedCount { get; init; }
    public int ActiveCount { get; init; }
    public int PendingCount { get; init; }
    public int OtherCount { get; init; }
    public int TotalVehicles { get; init; }
    public int ApprovedVehicles { get; init; }
    public List<OwnerDashboardMonth> MonthlyRevenue { get; init; } = [];
    public List<OwnerDashboardBooking> RecentBookings { get; init; } = [];
}

public sealed record OwnerDashboardMonth(string Month, string Label, decimal Value);
public sealed record OwnerDashboardBooking(long Id, string BookingCode, DateTime StartDate,
    DateTime EndDate, decimal TotalAmount, string Status, DateTime UpdatedAt);
