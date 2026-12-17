using System.Text.Json;

namespace MoveVN.Application.Modules.Assistant;

public interface IAssistantDraftService
{
    Task<DraftResponse?> GetAsync(Guid conversationId, long userId, CancellationToken ct);
    Task<DraftResponse> PatchAsync(Guid conversationId, long userId, int? version, JsonElement patch,
        CancellationToken ct, Guid? operationId = null);
    Task<DraftResponse> PrepareAsync(Guid conversationId, long userId, int? version,
        CancellationToken ct, Guid? operationId = null);
    Task<ConfirmActionResponse> ConfirmAsync(string token, long userId, ConfirmActionRequest request,
        CancellationToken ct, Guid? operationId = null);
    Task<object> PaymentLinkAsync(Guid conversationId, long userId, CancellationToken ct,
        Guid? operationId = null);
    Task<object> PaymentStatusAsync(long bookingId, long userId, CancellationToken ct);
}

public interface IAssistantConversationStateReader
{
    Task<ConversationState> LoadAsync(Guid id, long userId, CancellationToken ct);
}
