using System.Text.Json;
using MoveVN.Application.Common.Models;

namespace MoveVN.Application.Modules.Assistant;

public record SendAssistantMessageRequest(Guid ClientMessageId, string Content)
{
    public string? UiLocale { get; init; }
    public AssistantVehicleContext? Context { get; init; }
}
public record AssistantVehicleContext(long VehicleId, string Source = "vehicle_detail", Guid? SourceMessageId = null);
public record AssistantSelectedVehicle(long Id, string Name);
public record AssistantHandoffRequest(bool Confirmed, string Subject, string Message);
public record AssistantFeedbackRequest(Guid MessageId, bool Helpful);
public record AssistantConversationResponse(Guid Id, string Status, long? TicketId, DateTime CreatedAt);
public record AssistantMessageResponse(Guid Id, Guid ConversationId, string Content, string Status,
    AssistantAnswer? Answer, string? ErrorCode, long? TicketMessageId, DateTime CreatedAt)
{
    public AssistantVehicleContext? Context { get; init; }
    public long? TurnSequence { get; init; }
    public int? StateVersion { get; init; }
    public int? DraftVersion { get; init; }
    public DateTime? AcceptedAt { get; init; }
    public DateTime? StartedAt { get; init; }
    public DateTime? DeadlineAt { get; init; }
    public DateTime? CompletedAt { get; init; }
    public DateTime ServerNow { get; init; } = DateTime.UtcNow;
    public string? Phase { get; init; }
    public string? ProjectionStatus { get; init; }
    public string? Outcome { get; init; }
    public AssistantDiagnostics? Diagnostics { get; init; }
}
public record AssistantDiagnostics(string Code, bool Retryable, int? RetryAfterSeconds, string TraceId);
public record AssistantTimelineItem(string Id, string Role, string Content, DateTime CreatedAt,
    string Status, AssistantAnswer? Answer = null, Guid? RequestId = null, string? AttachmentUrls = null)
{
    public AssistantVehicleContext? Context { get; init; }
    public string? ErrorCode { get; init; }
    public long? TurnSequence { get; init; }
    public int? StateVersion { get; init; }
    public int? DraftVersion { get; init; }
    public DateTime? DeadlineAt { get; init; }
    public string? Phase { get; init; }
    public string? ProjectionStatus { get; init; }
}
public record AssistantHistoryItem(string Role, string Content)
{
    public Guid? MessageId { get; init; }
    public DateTime? ReceivedAt { get; init; }
    public JsonElement? References { get; init; }
    public AssistantRentalPeriod? RentalPeriod { get; init; }
}
public record AssistantSource(int Id, int Version, string Title, string Slug, string Excerpt)
{
    public string? ContentType { get; init; }
    public string? PolicyKey { get; init; }
    public string? PolicyScope { get; init; }
    public DateTime? EffectiveFromUtc { get; init; }
    public DateTime? EffectiveToUtc { get; init; }
    public int? SupersedesPageId { get; init; }
    public string? ContentHash { get; init; }
    public string? ChunkId { get; init; }
    public DateTime? RetrievedAt { get; init; }
}
public record AssistantSourceReference(int Id, int Version);
public record AssistantToolCall(string Name, JsonElement Arguments);
public record AssistantToolResult(string Name, JsonElement Data);
public record AssistantAction(string Type, string? ResourceId = null);
public record AssistantAnswer(string Content, IReadOnlyList<AssistantSource> Sources,
    IReadOnlyList<AssistantToolResult> Cards, IReadOnlyList<AssistantAction> Actions)
{
    public AssistantSelectedVehicle? SelectedVehicle { get; init; }
    public string ReplyLocale { get; init; } = "vi";
    public string? ReasonCode { get; init; }
    public AssistantRentalPeriod? RentalPeriod { get; init; }
    public bool RentalPeriodIsSnapshot { get; init; }
    public IReadOnlyList<AssistantBlock> Blocks { get; init; } = [];
    public IReadOnlyList<string> QuickReplies { get; init; } = [];
    public string? Outcome { get; init; }
    [System.Text.Json.Serialization.JsonIgnore]
    public IReadOnlyList<AssistantToolResult> BusinessEvidence { get; init; } = [];
    [System.Text.Json.Serialization.JsonIgnore]
    public bool PolicyVerified { get; init; }
    [System.Text.Json.Serialization.JsonIgnore]
    public string? VerificationDigest { get; init; }
}
public record AssistantPlan(string Query, IReadOnlyList<AssistantToolCall> Tools)
{
    public JsonElement? RentalUpdate { get; init; }
    public JsonElement? RentalPeriod { get; init; }
    public string? PolicyQuery { get; init; }
    public string? Intent { get; init; }
}
public record AssistantRentalPeriod(string? StartAt, string? EndAt);
public record AssistantRetrievalHit(int Id, int Version, string Excerpt)
{
    public string? PolicyKey { get; init; }
    public string? PolicyScope { get; init; }
    public DateTime? EffectiveFromUtc { get; init; }
    public DateTime? EffectiveToUtc { get; init; }
    public int? SupersedesPageId { get; init; }
    public string? ContentHash { get; init; }
    public string? ChunkId { get; init; }
}
public record AssistantPolicyDocument(int Id, int Version, string Title, string Content)
{
    public string? PolicyKey { get; init; }
    public string? PolicyScope { get; init; }
    public DateTime? EffectiveFromUtc { get; init; }
    public DateTime? EffectiveToUtc { get; init; }
    public int? SupersedesPageId { get; init; }
    public string? ContentHash { get; init; }
    public string? ChunkId { get; init; }
}
public record AssistantCompletion(string Content, IReadOnlyList<AssistantSourceReference> Sources, bool SuggestHandoff)
{
    [System.Text.Json.Serialization.JsonIgnore]
    public bool SafeRefusal { get; init; }
    // Set by the trusted adapter, never accepted as a provider-controlled flag.
    [System.Text.Json.Serialization.JsonIgnore]
    public bool EvidenceFree { get; init; }
    [System.Text.Json.Serialization.JsonIgnore]
    public string? VerificationDigest { get; init; }
}
public record AssistantGenerationRequest(IReadOnlyList<AssistantHistoryItem> History,
    IReadOnlyList<AssistantSource> Sources, IReadOnlyList<AssistantToolResult> ToolResults);
public record AssistantVerification(bool Supported, string ReasonCode);
public interface IAssistantEvidenceVerifier
{
    Task<AssistantVerification> VerifyAsync(string content, IReadOnlyList<AssistantSource> sources, CancellationToken ct);
}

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
