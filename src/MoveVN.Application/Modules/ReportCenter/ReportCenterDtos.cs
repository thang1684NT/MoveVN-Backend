using MoveVN.Application.Modules.Reporting.DTOs;

namespace MoveVN.Application.Modules.ReportCenter;

public sealed class ReportDefinition
{
    public string Kind { get; set; } = "bookings";
    public string RangeMode { get; set; } = "last30days";
    public DateOnly? FromDate { get; set; }
    public DateOnly? ToDate { get; set; }
    public string Granularity { get; set; } = "day";
    public string? Keyword { get; set; }
    public string? Status { get; set; }
    public bool OnlyWithoutBookings { get; set; }
    public string? VehicleType { get; set; }
    public int? BrandId { get; set; }
    public int? ModelId { get; set; }
    public string? City { get; set; }
    public List<string> Columns { get; set; } = [];
}

public class SaveReportTemplateRequest
{
    public string Name { get; set; } = string.Empty;
    public ReportDefinition Definition { get; set; } = new();
}
public sealed class CreateReportExportRequest : SaveReportTemplateRequest { }
public sealed class SaveReportScheduleRequest
{
    public string Name { get; set; } = string.Empty;
    public Guid TemplateId { get; set; }
    public string Frequency { get; set; } = "weekly";
    public int Day { get; set; } = 1;
    public int Hour { get; set; } = 8;
    public bool Enabled { get; set; } = true;
}
public sealed class ReportJobListRequest
{
    public int Page { get; set; } = 1;
    public int PageSize { get; set; } = 10;
    public string? Status { get; set; }
}
public sealed record ReportColumn(string Id, string Label);
public sealed record ReportKind(string Id, string Label, List<ReportColumn> Columns);
public sealed record ReportCenterCatalog(List<ReportKind> Kinds, int MaxRows, int RetentionDays, string TimeZone);
public sealed record ReportTemplateResponse(Guid Id, string Name, ReportDefinition Definition, DateTime CreatedAt, DateTime UpdatedAt);
public sealed record ReportScheduleResponse(Guid Id, string Name, Guid TemplateId, string TemplateName, string Frequency,
    int Day, int Hour, bool Enabled, DateTime NextRunAt, DateTime? LastRunAt);
public sealed record ReportExportResponse(Guid Id, string Name, string Kind, string Status, ReportDefinition Definition,
    DateOnly FromDate, DateOnly ToDate, Guid? ScheduleId, DateTime? ScheduledFor, int Attempts, int? RowCount, string? FileName,
    int? FileSize, string? Error, DateTime CreatedAt, DateTime? StartedAt, DateTime? CompletedAt, DateTime? ExpiresAt, bool CanDownload);
public sealed record ReportFile(byte[] Content, string FileName, int RowCount);
public sealed class ReportCenterException(int statusCode, string message) : Exception(message)
{
    public int StatusCode { get; } = statusCode;
}
