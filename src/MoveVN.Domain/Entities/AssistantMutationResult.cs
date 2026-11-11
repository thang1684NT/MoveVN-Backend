namespace MoveVN.Domain.Entities;

public sealed class AssistantMutationResult
{
    public Guid Id { get; set; }
    public Guid ConversationId { get; set; }
    public string ProtectedResultJson { get; set; } = "";
}
