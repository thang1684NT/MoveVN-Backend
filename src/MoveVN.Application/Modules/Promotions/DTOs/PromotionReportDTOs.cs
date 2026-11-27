namespace MoveVN.Application.Modules.Promotions.DTOs;

public class PromotionReportFilter
{
    public DateOnly? From { get; set; }
    public DateOnly? To { get; set; }
    public string? Funding { get; set; }
    public string? Scope { get; set; }
    public string? VehicleType { get; set; }
}

public class PromotionManagementFilter
{
    public string? Keyword { get; set; }
    public string? Funding { get; set; }
    public string? Scope { get; set; }
    public string? Status { get; set; }
    public int Page { get; set; } = 1;
    public int PageSize { get; set; } = 10;
}

public record PromotionPage<T>(List<T> Items, int Total, int Page, int PageSize);

public record PromotionManagementSummary(int Total, int Active, int Upcoming, int Pending, int NearLimit);

public record PromotionManagementResponse(
    PromotionPage<PromotionResponse> Programs, PromotionManagementSummary Summary);

/// <summary>
/// Counts refer to applications, grouped by application date in Vietnam time.
/// Amounts include only non-released applications on currently Completed bookings.
/// Allocation annotations are never evidence of a cash disbursement or ROI.
/// </summary>
public class PromotionReportMetrics
{
    public int Total { get; set; }
    public int Completed { get; set; }
    public int Held { get; set; }
    public int Released { get; set; }
    public int Other { get; set; }
    public decimal Discount { get; set; }
    public decimal SystemShare { get; set; }
    public decimal OwnerShare { get; set; }
}

public record PromotionReportPoint(string Period, PromotionReportMetrics Metrics);
public record PromotionReportCampaign(
    long Id, string Code, string Name, string Funding, string Scope,
    string DiscountType, string VehicleType, PromotionReportMetrics Metrics);
public record PromotionReportStatus(string Status, int Count);

public class PromotionReportResponse
{
    public DateOnly From { get; set; }
    public DateOnly To { get; set; }
    public string Granularity { get; set; } = "Day";
    public string TimeZone { get; set; } = "Asia/Ho_Chi_Minh";
    public DateTime GeneratedAt { get; set; }
    public PromotionReportMetrics Summary { get; set; } = new();
    public List<PromotionReportPoint> Trend { get; set; } = [];
    public List<PromotionReportCampaign> Campaigns { get; set; } = [];
    public List<PromotionReportStatus> BookingStatuses { get; set; } = [];
}

public class PromotionReportUsage : PromotionUsageResponse
{
    public string BookingStatus { get; set; } = "Unknown";
    public string Category { get; set; } = "Other";
    public long? OwnerId { get; set; }
    public string? OwnerName { get; set; }
}

public record PromotionReportOwner(
    long OwnerId, string OwnerName, string Status, DateTime? AcceptedAt,
    DateTime? UpdatedAt, PromotionReportMetrics Metrics);
