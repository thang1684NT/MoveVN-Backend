namespace MoveVN.Domain.Entities;

public class AssistantBookingDraft
{
    public Guid Id { get; set; } = Guid.NewGuid();
    public Guid ConversationId { get; set; }
    public long UserId { get; set; }
    public int Version { get; set; } = 1;
    public string Status { get; set; } = "Collecting";
    public string SlotsJson { get; set; } = "{}";
    public string? QuoteJson { get; set; }
    public decimal? PreviousTotal { get; set; }
    public long? BookingId { get; set; }
    public DateTime CreatedAt { get; set; } = DateTime.UtcNow;
    public DateTime UpdatedAt { get; set; } = DateTime.UtcNow;
    public DateTime ExpiresAt { get; set; } = DateTime.UtcNow.AddHours(24);
}

public class AssistantConfirmation
{
    // Random 256-bit bearer tokens are hashed before persistence.
    public string TokenHash { get; set; } = string.Empty;
    public Guid ConversationId { get; set; }
    public long UserId { get; set; }
    public Guid? DraftId { get; set; }
    public int DraftVersion { get; set; }
    public long? BookingId { get; set; }
    public string Kind { get; set; } = "booking";
    public string? DraftSnapshotJson { get; set; }
    public string QuoteHash { get; set; } = string.Empty;
    public string QuoteJson { get; set; } = "{}";
    public DateTime CreatedAt { get; set; } = DateTime.UtcNow;
    public DateTime ExpiresAt { get; set; } = DateTime.UtcNow.AddMinutes(10);
    public DateTime? ConsumedAt { get; set; }
    public string? ResultJson { get; set; }
    public string? RequestHash { get; set; }
}

public class AssistantTrace
{
    public Guid Id { get; set; } = Guid.NewGuid();
    public Guid ConversationId { get; set; }
    public Guid MessageId { get; set; }
    public int Step { get; set; }
    public string Tool { get; set; } = string.Empty;
    public string ArgsJson { get; set; } = "{}";
    public string Status { get; set; } = string.Empty;
    public long LatencyMs { get; set; }
    public string ResultSummary { get; set; } = string.Empty;
    public string? Model { get; set; }
    public string? ReplyLocale { get; set; }
    public string? Outcome { get; set; }
    public string? ReasonCode { get; set; }
    public bool ContextLimited { get; set; }
    public int Tokens { get; set; }
    public DateTime CreatedAt { get; set; } = DateTime.UtcNow;
}

public class AssistantCaseBacklog
{
    public Guid Id { get; set; } = Guid.NewGuid();
    public Guid ConversationId { get; set; }
    public Guid? MessageId { get; set; }
    public string Reason { get; set; } = string.Empty;
    public string RedactedQuestion { get; set; } = string.Empty;
    public string Status { get; set; } = "PendingReview";
    public DateTime CreatedAt { get; set; } = DateTime.UtcNow;
}
