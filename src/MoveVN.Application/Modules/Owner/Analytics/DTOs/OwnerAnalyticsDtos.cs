using System.Text.Json.Serialization;
using MoveVN.Application.Common.Models;
using MoveVN.Application.Modules.Reporting.DTOs;

namespace MoveVN.Application.Modules.Owner.Analytics;

public sealed class OwnerAnalyticsRequest
{
    public DateOnly? FromDate { get; set; }
    public DateOnly? ToDate { get; set; }
    public string Granularity { get; set; } = "day";
    public long? VehicleId { get; set; }
    public string Sort { get; set; } = "income";
    public int Page { get; set; } = 1;
    public int PageSize { get; set; } = 10;
    public int BookingPage { get; set; } = 1;
    public int DisputePage { get; set; } = 1;
    public string? Section { get; set; }
    public string? BookingKeyword { get; set; }
    public string? BookingStatus { get; set; }
    public long? PromotionId { get; set; }

    public ReportPeriod Validate(DateTime now)
    {
        if (VehicleId is <= 0 || Page is < 1 or > 100000 || PageSize is < 1 or > 50
            || BookingPage is < 1 or > 100000 || DisputePage is < 1 or > 100000)
            throw new ArgumentException("Bộ lọc xe hoặc phân trang không hợp lệ.");
        if (Sort is not ("income" or "bookings" or "utilization" or "disputes" or "platformRevenue"))
            throw new ArgumentException("Cách sắp xếp không hợp lệ.");
        return ReportPeriod.Create(new() { FromDate = FromDate, ToDate = ToDate, Granularity = Granularity }, now);
    }
}

public sealed class OwnerAnalyticsResponse
{
    public bool IsSystemScope { get; init; }
    public required ReportPeriod Period { get; init; }
    public required ReportPeriod ComparisonPeriod { get; init; }
    public DateTime GeneratedAt { get; init; }
    public string TimeZone { get; init; } = "Asia/Ho_Chi_Minh (UTC+7)";
    public required OwnerAnalyticsMetrics Summary { get; init; }
    public required OwnerAnalyticsMetrics PreviousSummary { get; init; }
    public int CompletedWithoutDateCount { get; init; }
    public List<OwnerVehicleOption> VehicleOptions { get; init; } = [];
    public List<OwnerTrendPoint> Trend { get; init; } = [];
    public List<OwnerVehicleAnalytics> TopBookedVehicles { get; init; } = [];
    public List<OwnerVehicleAnalytics> TopIncomeVehicles { get; init; } = [];
    public PagedResult<OwnerVehicleAnalytics> Vehicles { get; init; } = new();
    public PagedResult<VehicleAnalyticsBooking> BookingHistory { get; init; } = new();
    public IReadOnlyList<OwnerRecentBooking> RecentBookings { get; init; } = [];
    public PagedResult<VehicleAnalyticsDispute> Disputes { get; init; } = new();
    public List<OwnerAnalyticsDefinition> Definitions { get; init; } = [];
    [JsonIgnore] public List<OwnerVehicleAnalytics> AllVehicles { get; init; } = [];
}

public class OwnerAnalyticsMetrics
{
    public int Vehicles { get; init; }
    public int BookingsCreated { get; init; }
    public int ConfirmedBookings { get; init; }
    public int CancelledBookings { get; init; }
    public int RejectedBookings { get; init; }
    public int CompletedTrips { get; init; }
    public decimal CompletedTripValue { get; init; }
    public OwnerTripRevenue? Revenue { get; init; }
    public decimal CancellationIncome { get; init; }
    public decimal? TotalOwnerIncome => Revenue is null ? null : Revenue.AfterFee + CancellationIncome;
    public decimal WalletIncome { get; init; }
    public decimal WalletSurchargeIncome { get; init; }
    public decimal DirectRentalIncome { get; init; }
    public decimal DirectRentalPlanned { get; init; }
    public decimal ExternalSurchargeIncome { get; init; }
    public decimal TotalReceived => WalletIncome + DirectRentalIncome + ExternalSurchargeIncome;
    public decimal BookingEarnings { get; init; }
    public decimal SponsorIncome { get; init; }
    public decimal IncomeReversals { get; init; }
    public int BookedDays { get; init; }
    public int FleetDays { get; init; }
    public int VehiclesWithoutBookings { get; init; }
    public int ReviewCount { get; init; }
    public decimal? AverageRating { get; init; }
    public decimal PlatformRevenue { get; init; }
    public int DisputesCreated { get; init; }
    public int OpenDisputes { get; init; }
    public int ResolvedDisputes { get; init; }
    public int LifetimeDisputes { get; init; }
    public int DisputedBookings { get; init; }
    public decimal CancellationRate => BookingsCreated == 0 ? 0 : Math.Round(100m * CancelledBookings / BookingsCreated, 2);
    public decimal UtilizationRate => FleetDays == 0 ? 0 : Math.Round(100m * BookedDays / FleetDays, 2);
}

public sealed class OwnerVehicleAnalytics : OwnerAnalyticsMetrics
{
    public long VehicleId { get; init; }
    public string Name { get; init; } = "";
    public string LicensePlate { get; init; } = "";
    public string VehicleType { get; init; } = "";
    public string Status { get; init; } = "";
    public string? ImageUrl { get; init; }
}

public sealed record OwnerVehicleOption(long VehicleId, string Name, string LicensePlate);
public sealed record OwnerTrendPoint(string Period, string Label, int BookingsCreated, int ConfirmedBookings,
    int CompletedTrips, decimal CompletedTripValue, decimal WalletIncome)
{
    public OwnerTripRevenue? Revenue { get; init; }
    public decimal CancellationIncome { get; init; }
    public decimal? TotalOwnerIncome => Revenue is null ? null : Revenue.AfterFee + CancellationIncome;
    public decimal WalletSurchargeIncome { get; init; }
    public decimal DirectRentalIncome { get; init; }
    public decimal DirectRentalPlanned { get; init; }
    public decimal ExternalSurchargeIncome { get; init; }
    public decimal TotalReceived => WalletIncome + DirectRentalIncome + ExternalSurchargeIncome;
}
public sealed record OwnerAnalyticsDefinition(string Key, string Label, string Description);
public sealed record OwnerRecentBooking(long Id, long VehicleId, string BookingCode, DateTime CreatedAt, string Status,
    decimal TotalAmount, decimal DepositRequired, decimal DirectPlanned);
public sealed record VehicleAnalyticsBooking(long Id, string BookingCode, DateTime CreatedAt,
    DateTime StartDate, DateTime EndDate, string Status, decimal TotalAmount);
public sealed record VehicleAnalyticsDispute(long Id, long BookingId, string BookingCode,
    DateTime CreatedAt, string Status, DateTime? ResolvedAt, bool IsTrafficFine);
