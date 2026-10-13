namespace MoveVN.Domain.Entities;

// Delivery queue only. MongoDB remains the authoritative audit history.
public sealed class AuditOutboxEvent
{
    public long Id { get; set; }
    public long? LegacyAuditId { get; set; }
    public string Payload { get; set; } = string.Empty;
    public DateTime CreatedAt { get; set; } = DateTime.UtcNow;
    public DateTime? DeliveredAt { get; set; }
    public DateTime? NextAttemptAt { get; set; }
    public int Attempts { get; set; }
    public string? LastError { get; set; }
}
