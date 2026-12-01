namespace MoveVN.Application.Modules.Reporting.DTOs;

public sealed class StatisticalReportRequest
{
    public DateOnly? FromDate { get; set; }
    public DateOnly? ToDate { get; set; }
    public string Granularity { get; set; } = "day";
}

public sealed record ReportPeriod(DateOnly FromDate, DateOnly ToDate, string Granularity)
{
    public const int MaxDays = 366;
    public int Days => ToDate.DayNumber - FromDate.DayNumber + 1;
    public DateTime StartUtc => FromDate.ToDateTime(TimeOnly.MinValue, DateTimeKind.Utc).AddHours(-7);
    public DateTime EndUtc => ToDate.AddDays(1).ToDateTime(TimeOnly.MinValue, DateTimeKind.Utc).AddHours(-7);
    [System.Text.Json.Serialization.JsonIgnore]
    public ReportPeriod Previous => new(FromDate.AddDays(-Days), FromDate.AddDays(-1), Granularity);

    public static ReportPeriod Create(StatisticalReportRequest request, DateTime utcNow)
    {
        if (request.FromDate.HasValue != request.ToDate.HasValue)
            throw new ArgumentException("Vui lòng chọn cả ngày bắt đầu và ngày kết thúc.");
        var today = DateOnly.FromDateTime(utcNow.AddHours(7));
        var from = request.FromDate ?? today.AddDays(-29);
        var to = request.ToDate ?? today;
        // Keep both this period and its comparison representable as UTC timestamps.
        if (from.Year < 2000 || to.Year > 9998 || to < from)
            throw new ArgumentException("Khoảng ngày không hợp lệ (từ năm 2000 đến 9998, ngày bắt đầu không sau ngày kết thúc).");
        if (to.DayNumber - from.DayNumber + 1 > MaxDays)
            throw new ArgumentException($"Khoảng báo cáo tối đa {MaxDays} ngày.");
        if (to > today)
            throw new ArgumentException("Ngày kết thúc không được ở tương lai.");
        var mode = request.Granularity?.Trim().ToLowerInvariant();
        if (mode is not ("day" or "week" or "month"))
            throw new ArgumentException("Cách nhóm dữ liệu phải là day, week hoặc month.");
        return new(from, to, mode);
    }

    public DateOnly Bucket(DateOnly date) => Granularity switch
    {
        "month" => new(date.Year, date.Month, 1),
        "week" => date.AddDays(-(((int)date.DayOfWeek + 6) % 7)),
        _ => date
    };
}

public sealed class StatisticalReportResponse
{
    public required ReportPeriod Period { get; init; }
    public required ReportPeriod ComparisonPeriod { get; init; }
    public DateTime GeneratedAt { get; init; }
    public string TimeZone { get; init; } = "Asia/Ho_Chi_Minh (UTC+7)";
    public required ReportMetrics Summary { get; init; }
    public required ReportMetrics PreviousSummary { get; init; }
    public BookingFinancialAmounts BookingFinancials { get; init; } = new();
    public required ReportSnapshot Snapshot { get; init; }
    public List<ReportTrendPoint> Trend { get; init; } = [];
    public List<ReportBreakdown> BookingStatuses { get; init; } = [];
    public List<ReportBreakdown> VehicleTypes { get; init; } = [];
    public List<ReportBreakdown> TicketStatuses { get; init; } = [];
    public List<ReportBreakdown> TicketCategories { get; init; } = [];
    public List<ReportBreakdown> TicketPriorities { get; init; } = [];
    public List<ReportBreakdown> DisputeStatuses { get; init; } = [];
    public List<TopVehicleReport> TopVehicles { get; init; } = [];
    public List<StaffTicketReport> StaffPerformance { get; init; } = [];
}

public sealed class ReportMetrics
{
    public int BookingsCreated { get; init; }
    public int CompletedBookings { get; init; }
    public int CancelledBookings { get; init; }
    public int RejectedBookings { get; init; }
    public int CompletionEvents { get; init; }
    public decimal BookingValue { get; init; }
    public decimal RecordedRevenue { get; init; }
    public int RevenueTransactions { get; init; }
    public int NewUsers { get; init; }
    public int NewVehicles { get; init; }
    public int TicketsCreated { get; init; }
    public int TicketsResolved { get; init; }
    public decimal? AverageResolutionHours { get; init; }
    public int DisputesCreated { get; init; }
    public int DisputesResolved { get; init; }
    public decimal CompletionRate => BookingsCreated == 0 ? 0 : Math.Round(100m * CompletedBookings / BookingsCreated, 2);
    public decimal CancellationRate => BookingsCreated == 0 ? 0 : Math.Round(100m * CancelledBookings / BookingsCreated, 2);
}

public sealed class ReportSnapshot
{
    public int TotalUsers { get; init; }
    public int ActiveUsers { get; init; }
    public int TotalVehicles { get; init; }
    public int ApprovedVehicles { get; init; }
    public int PendingVehicles { get; init; }
    public int PendingBookings { get; init; }
    public int ActiveBookings { get; init; }
    public int OpenTickets { get; init; }
    public int UnassignedTickets { get; init; }
    public int UrgentTickets { get; init; }
    public int OpenDisputes { get; init; }
}

public sealed record ReportBreakdown(string Key, int Count);
public sealed record ReportTrendPoint(string Period, string Label, int BookingsCreated, int CompletionEvents,
    decimal RecordedRevenue, int NewUsers, int NewVehicles, int TicketsCreated);
public sealed record TopVehicleReport(long VehicleId, string VehicleName, string VehicleType,
    int BookingsCreated, int CompletedBookings, decimal CompletedBookingValue);
public sealed record StaffTicketReport(long StaffId, string StaffName, int AssignedTickets,
    int OpenTickets, int ResolvedInPeriod, decimal? AverageResolutionHours);
