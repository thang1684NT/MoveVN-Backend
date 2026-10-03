using System.Text.Json;
using MoveVN.Application.Common.Models;

namespace MoveVN.Application.Modules.Assistant;

public record SendAssistantMessageRequest(Guid ClientMessageId, string Content);
public record AssistantHandoffRequest(bool Confirmed, string Subject, string Message);
public record AssistantFeedbackRequest(Guid MessageId, bool Helpful);
public record AssistantConversationResponse(Guid Id, string Status, long? TicketId, DateTime CreatedAt);
public record AssistantMessageResponse(Guid Id, Guid ConversationId, string Content, string Status,
    AssistantAnswer? Answer, string? ErrorCode, long? TicketMessageId, DateTime CreatedAt);
public record AssistantTimelineItem(string Id, string Role, string Content, DateTime CreatedAt,
    string Status, AssistantAnswer? Answer = null, Guid? RequestId = null, string? AttachmentUrls = null);
public record AssistantHistoryItem(string Role, string Content);
public record AssistantSource(int Id, int Version, string Title, string Slug, string Excerpt);
public record AssistantSourceReference(int Id, int Version);
public record AssistantToolCall(string Name, JsonElement Arguments);
public record AssistantToolResult(string Name, JsonElement Data);
public record AssistantAction(string Type, string? ResourceId = null);
public record AssistantAnswer(string Content, IReadOnlyList<AssistantSource> Sources,
    IReadOnlyList<AssistantToolResult> Cards, IReadOnlyList<AssistantAction> Actions)
{
    public IReadOnlyList<AssistantBlock> Blocks { get; init; } = [];
    public IReadOnlyList<string> QuickReplies { get; init; } = [];
}
public record AssistantPlan(string Query, IReadOnlyList<AssistantToolCall> Tools)
{
    public string? PolicyQuery { get; init; }
}
public record AssistantRetrievalHit(int Id, int Version, string Excerpt);
public record AssistantPolicyDocument(int Id, int Version, string Title, string Content);
public record AssistantCompletion(string Content, IReadOnlyList<AssistantSourceReference> Sources, bool SuggestHandoff)
{
    // Set by the trusted adapter, never accepted as a provider-controlled flag.
    [System.Text.Json.Serialization.JsonIgnore]
    public bool EvidenceFree { get; init; }
}
public record AssistantGenerationRequest(IReadOnlyList<AssistantHistoryItem> History,
    IReadOnlyList<AssistantSource> Sources, IReadOnlyList<AssistantToolResult> ToolResults);

public interface IAssistantService
{
    Task<AssistantConversationResponse> CreateAsync(long userId, CancellationToken ct);
    Task<PagedResult<AssistantConversationResponse>> ListAsync(long userId, int page, int pageSize, CancellationToken ct);
    Task<PagedResult<AssistantTimelineItem>> HistoryAsync(Guid id, long userId, bool staff, int page, int pageSize, CancellationToken ct);
    Task<AssistantMessageResponse> SendAsync(Guid id, long userId, SendAssistantMessageRequest request, CancellationToken ct);
    Task<AssistantMessageResponse> GetMessageAsync(Guid id, Guid messageId, long userId, CancellationToken ct);
    Task<AssistantConversationResponse> HandoffAsync(Guid id, long userId, AssistantHandoffRequest request, CancellationToken ct);
    Task FeedbackAsync(Guid id, long userId, AssistantFeedbackRequest request, CancellationToken ct);
    Task<AssistantConversationResponse?> ClaimAsync(long ticketId, long staffId, CancellationToken ct);
    Task<Guid?> GetTicketConversationAsync(long ticketId, CancellationToken ct);
}

public interface IAssistantAiClient
{
    Task<AssistantPlan> PlanAsync(IReadOnlyList<AssistantHistoryItem> history, CancellationToken ct);
    Task<AssistantCompletion> CompleteAsync(AssistantGenerationRequest request, CancellationToken ct);
}

public interface IAssistantRetrievalClient
{
    Task<IReadOnlyList<AssistantRetrievalHit>> RetrieveAsync(string query, CancellationToken ct);
}

public interface IAssistantTools
{
    Task<AssistantToolResult> ExecuteAsync(long userId, AssistantToolCall call, CancellationToken ct);
}

public interface IAssistantProcessor
{
    Task ProcessPendingAsync(CancellationToken ct);
    Task ProcessMessageAsync(Guid messageId, CancellationToken ct);
}

public interface IAssistantScheduler { void WakeUp(); }

public interface IAssistantTicketGuard
{
    Task<IAssistantTicketLease> BeginAsync(long ticketId, long actorId, bool staff, CancellationToken ct);
    Task<bool> TryQueueNotificationAsync(long ticketId, MoveVN.Application.Modules.Notifications.DTOs.CreateNotificationRequest request, CancellationToken ct);
}

public interface IAssistantTicketLease : IAsyncDisposable
{
    bool IsAssistantTicket { get; }
    Task CommitAsync(CancellationToken ct);
}

public sealed class AssistantProviderException(string code) : Exception(code)
{
    public string Code { get; } = code;
}
