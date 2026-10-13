namespace MoveVN.Domain.Entities;

public sealed class ReportExportJob
{
    public Guid Id { get; set; }
    public long CreatedBy { get; set; }
    public string Name { get; set; } = string.Empty;
    public string Kind { get; set; } = string.Empty;
    public string DefinitionJson { get; set; } = string.Empty;
    public DateOnly FromDate { get; set; }
    public DateOnly ToDate { get; set; }
    public Guid? ScheduleId { get; set; }
    public DateTime? ScheduledFor { get; set; }
    public string Status { get; set; } = "Pending";
    public int Attempts { get; set; }
    public Guid? LeaseToken { get; set; }
    public DateTime? LeaseUntil { get; set; }
    public string? Error { get; set; }
    public int? RowCount { get; set; }
    public string? FileName { get; set; }
    public int? FileSize { get; set; }
    public byte[]? FileContent { get; set; }
    public DateTime CreatedAt { get; set; }
    public DateTime? StartedAt { get; set; }
    public DateTime? CompletedAt { get; set; }
    public DateTime? ExpiresAt { get; set; }
}
