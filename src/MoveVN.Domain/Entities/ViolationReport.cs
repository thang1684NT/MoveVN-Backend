namespace MoveVN.Domain.Entities;

// Kept separate from the legacy booking-only Report entity and financial disputes.
public sealed class ViolationReport
{
    public Guid Id { get; set; } = Guid.NewGuid();
    public long ReporterId { get; set; }
    public string TargetType { get; set; } = "";
    public long TargetId { get; set; }
    public string TargetLabel { get; set; } = "";
    public string TargetSnapshot { get; set; } = "{}";
    public string Reason { get; set; } = "";
    public string Description { get; set; } = "";
    public string EvidenceJson { get; set; } = "[]";
    public string? ChatMessageId { get; set; }
    public string? ChatEvidenceJson { get; set; }
    public string? AppealJson { get; set; }
    public bool AppealPending { get; set; }
    public string Status { get; set; } = "Open";
    public long? AssignedTo { get; set; }
    public string? Decision { get; set; }
    public string? Resolution { get; set; }
    public DateTime CreatedAt { get; set; } = DateTime.UtcNow;
    public DateTime UpdatedAt { get; set; } = DateTime.UtcNow;
    public DateTime? ClosedAt { get; set; }
    public Guid Version { get; set; } = Guid.NewGuid();
}

public sealed class ViolationReportEvent
{
    public long Id { get; set; }
    public Guid ReportId { get; set; }
    public long ActorId { get; set; }
    public string Action { get; set; } = "";
    public string Note { get; set; } = "";
    public bool Internal { get; set; }
    public DateTime CreatedAt { get; set; } = DateTime.UtcNow;
}
