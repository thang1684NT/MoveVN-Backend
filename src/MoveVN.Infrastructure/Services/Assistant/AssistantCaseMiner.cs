using MoveVN.Domain.Entities;
namespace MoveVN.Infrastructure.Services.Assistant;
public sealed class AssistantCaseMiner(AssistantDocumentSession documents)
{
    public async Task AddAsync(Guid conversationId, Guid? messageId, string reason, string question, CancellationToken ct)
    {
        if (!await documents.AnyAsync<AssistantCaseBacklog>(x => x.ConversationId == conversationId && x.MessageId == messageId && x.Reason == reason, ct))
        {
            documents.Add(new AssistantCaseBacklog { Id = new Guid(System.Security.Cryptography.SHA256.HashData(System.Text.Encoding.UTF8.GetBytes($"{conversationId}:{messageId}:{reason}"))[..16]),
                ConversationId = conversationId, MessageId = messageId, Reason = reason,
                RedactedQuestion = "[restricted conversation reference; sha256:" + BookingDraftService.Hash(question) + "]" });
        }
    }
}
