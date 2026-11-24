namespace MoveVN.Domain.Entities;

public class AssistantConversation
{
    public Guid Id { get; set; } = Guid.NewGuid();
    public long UserId { get; set; }
    public string Status { get; set; } = "BotActive";
    public long? TicketId { get; set; }
    public string StateJson { get; set; } = "{}";
    public string? ReplyLocale { get; set; }
    public int StateVersion { get; set; }
    public long NextTurnSequence { get; set; }
    public long AppliedThroughSequence { get; set; }
    public string? AssignedVariant { get; set; }
    public DateTime CreatedAt { get; set; } = DateTime.UtcNow;
}

public class AssistantMessage
{
    public Guid Id { get; set; } = Guid.NewGuid();
    public Guid ConversationId { get; set; }
    public Guid ClientMessageId { get; set; }
    public string Content { get; set; } = string.Empty;
    public string? ReplyLocale { get; set; }
    public string? UiLocale { get; set; }
    public string? ContextJson { get; set; }
    public string Status { get; set; } = "Queued";
    public string? ResultJson { get; set; }
    public string? ErrorCode { get; set; }
    public Guid? AttemptId { get; set; }
    public DateTime? LeaseUntil { get; set; }
    public long? TicketMessageId { get; set; }
    public bool? Helpful { get; set; }
    public DateTime CreatedAt { get; set; } = DateTime.UtcNow;
    public DateTime? CompletedAt { get; set; }
    public long TurnSequence { get; set; }
    public DateTime? DeadlineAt { get; set; }
    public DateTime? StartedAt { get; set; }
    public string? WorkClass { get; set; }
    public int? StateVersion { get; set; }
    public int? DraftVersion { get; set; }
}

// Persisted with the business change; delivery is retried independently after commit.
public class AssistantNotification
{
    public Guid Id { get; set; } = Guid.NewGuid();
    public string PayloadJson { get; set; } = string.Empty;
    public DateTime AvailableAt { get; set; } = DateTime.UtcNow;
    public DateTime? SentAt { get; set; }
    public Guid? AttemptId { get; set; }
    public int Attempts { get; set; }
}
