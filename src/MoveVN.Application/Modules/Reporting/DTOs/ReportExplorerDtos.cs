using System.ComponentModel.DataAnnotations;

namespace MoveVN.Application.Modules.Reporting.DTOs;

public sealed class ReportExplorerRequest
{
    public DateOnly? FromDate { get; set; }
    public DateOnly? ToDate { get; set; }
    public string Granularity { get; set; } = "day";
    [Range(1, 100000)] public int Page { get; set; } = 1;
    [Range(1, 50)] public int PageSize { get; set; } = 10;
    [StringLength(100)] public string? Keyword { get; set; }
    public string? Status { get; set; }
    public bool OnlyWithoutBookings { get; set; }
    public string? VehicleType { get; set; }
    [Range(1, int.MaxValue)] public int? BrandId { get; set; }
    [Range(1, int.MaxValue)] public int? ModelId { get; set; }
    [StringLength(100)] public string? City { get; set; }

    public void ValidateVehicleFilters()
    {
        if (!string.IsNullOrEmpty(VehicleType) && VehicleType is not ("Car" or "Motorbike"))
            throw new ArgumentException("Loại xe không hợp lệ.");
        if (BrandId is <= 0 || ModelId is <= 0 || City?.Length > 100)
            throw new ArgumentException("Bộ lọc hãng, dòng xe hoặc thành phố không hợp lệ.");
    }

    public ReportPeriod Validate(DateTime utcNow)
    {
        ValidateVehicleFilters();
        if (Page is < 1 or > 100000 || PageSize is < 1 or > 50 || Keyword?.Length > 100)
            throw new ArgumentException("Phân trang hoặc từ khóa không hợp lệ.");
        if (!string.IsNullOrEmpty(Status) && !BookingReportSummary.Statuses.Contains(Status))
            throw new ArgumentException("Trạng thái booking không hợp lệ.");
        return ReportPeriod.Create(new() { FromDate = FromDate, ToDate = ToDate, Granularity = Granularity }, utcNow);
    }
}

public sealed record ReportPage<T>(List<T> Items, int TotalCount, int Page, int PageSize);
public sealed record BookingReportRow(long Id, string BookingCode, long VehicleId, string VehicleName,
    string CustomerName, string OwnerName, string Status, DateTime CreatedAt, DateTime StartDate, DateTime EndDate, decimal TotalAmount)
{
    public BookingFinancialAmounts Financials { get; init; } = new();
}
public sealed record BookingStatusMetric(string Status, int Count, decimal Percentage);
public sealed record BookingReportSummary(int TotalCreated, List<BookingStatusMetric> StatusesInPeriod)
{
    public static readonly string[] Statuses = ["Pending", "Approved", "DepositPaid", "Confirmed", "InProgress", "Returning", "Returned", "Completed", "Cancelled", "Rejected"];
}
public sealed record BookingExplorerReport(BookingReportSummary Summary, ReportPage<BookingReportRow> History)
{
    public BookingFinancialAmounts Financials { get; init; } = new();
}
public sealed record VehicleUsageRow(long VehicleId, string VehicleName, string LicensePlate,
    string VehicleType, string Status, int Bookings, int BookedDays);
public sealed record VehicleUsageDay(string Date, int VehiclesWithBookings, int Bookings);
public sealed record VehicleReportBrand(int Id, string Name, string VehicleType);
public sealed record VehicleReportModel(int Id, int BrandId, string Name);
public sealed record VehicleReportFilterOptions(List<string> VehicleTypes, List<VehicleReportBrand> Brands,
    List<VehicleReportModel> Models, List<string> Cities);
public sealed record VehicleUsageSummary(string Key, string Name, int VehicleCount, int VehiclesWithBookings,
    int Bookings, int BookedDays, decimal BookingValue)
{
    public string? BrandName { get; init; }
    public string? ModelName { get; init; }
}
public sealed record VehicleExplorerReport(int TotalVehicles, int VehiclesWithBookings, int VehiclesWithoutBookings,
    List<VehicleUsageDay> Daily, ReportPage<VehicleUsageRow> Vehicles)
{
    public List<VehicleUsageSummary> Brands { get; init; } = [];
    public List<VehicleUsageSummary> Models { get; init; } = [];
    public List<VehicleUsageSummary> Variants { get; init; } = [];
    public List<VehicleUsageSummary> Types { get; init; } = [];
    public VehicleReportFilterOptions FilterOptions { get; init; } = new([], [], [], []);
}
public sealed record NewUserReportRow(long UserId, string FullName, string Status, DateTime CreatedAt, List<string> Roles);
public sealed record AccountCreationPoint(string Period, int NewAccounts);
public sealed record AccountActivityPoint(string Period, long Events, int ActiveUsers);
public sealed record AccountActivityReport(bool Available, long? TotalEvents, int? ActiveUsers,
    List<AccountActivityPoint> Trend, List<ActivityEventCount> EventTypes);
public sealed record ActivityEventCount(string Event, long Count);
public sealed record UserExplorerReport(int NewAccounts, List<AccountCreationPoint> NewAccountTrend,
    ReportPage<NewUserReportRow> Accounts, AccountActivityReport Activity);
