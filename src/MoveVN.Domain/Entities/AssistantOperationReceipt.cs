namespace MoveVN.Domain.Entities;

// Durable coordination/replay metadata. Chat content remains in MongoDB or the transient sync outbox.
public sealed class AssistantOperationReceipt
{
    public Guid OperationId { get; set; }
    public long ActorId { get; set; }
    public Guid ConversationId { get; set; }
    public string Kind { get; set; } = "turn";
    public string IdempotencyKey { get; set; } = "";
    public string PayloadHash { get; set; } = "";
    public string Status { get; set; } = "Accepted";
    public long TurnSequence { get; set; }
    public long ProjectionSequence { get; set; }
    public long RequiredProjectionSequence { get; set; }
    public int StateVersion { get; set; }
    public int? DraftVersion { get; set; }
    public Guid? AttemptId { get; set; }
    public DateTime? LeaseUntil { get; set; }
    public DateTime AcceptedAt { get; set; } = DateTime.UtcNow;
    public DateTime? StartedAt { get; set; }
    public DateTime? DeadlineAt { get; set; }
    public DateTime? CompletedAt { get; set; }
    public DateTime UpdatedAt { get; set; } = DateTime.UtcNow;
    public string? ErrorCode { get; set; }
    public string? Outcome { get; set; }
    public string? Variant { get; set; }
    public string? WorkClass { get; set; }
    public long? ResourceId { get; set; }
    public Guid? ResultDocumentId { get; set; }
    // Restricted, protected recovery receipt for business operations; never a conversation history.
    public string? ResultJson { get; set; }
}
