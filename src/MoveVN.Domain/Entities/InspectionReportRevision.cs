namespace MoveVN.Domain.Entities;

public class InspectionReportRevision
{
    public long Id { get; set; }
    public long InspectionReportId { get; set; }
    public int Version { get; set; }
    public long ChangedBy { get; set; }
    public string Reason { get; set; } = string.Empty;
    public string SnapshotJson { get; set; } = string.Empty;
    public DateTime CreatedAt { get; set; } = DateTime.UtcNow;
}
