namespace MoveVN.Domain.Entities;

// Transactional bridge to MongoDB. Removed after the projection commits successfully.
public sealed class AssistantSyncEvent
{
    public long Id { get; set; }
    public Guid ConversationId { get; set; }
    public string PayloadJson { get; set; } = "[]";
    public DateTime CreatedAt { get; set; } = DateTime.UtcNow;
    public int Attempts { get; set; }
}

// Durable business idempotency keys; these are not chat history.
public sealed class AssistantBusinessLink
{
    public string Key { get; set; } = "";
    public Guid ConversationId { get; set; }
    public long TicketId { get; set; }
    public long? TicketMessageId { get; set; }
    public string? ContentHash { get; set; }
}
