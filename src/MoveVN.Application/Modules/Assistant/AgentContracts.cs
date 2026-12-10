using System.Text.Json;
using System.Text.Json.Nodes;
using System.Text.Json.Serialization;

namespace MoveVN.Application.Modules.Assistant;

public sealed class ConversationState
{
    public JsonObject ActiveFilters { get; set; } = new();
    public List<ShownVehicle> ShownVehicles { get; set; } = [];
    public long? FocusVehicleId { get; set; }
    public AssistantSelectedVehicle? SelectedVehicle { get; set; }
    public bool VehicleSelectionCleared { get; set; }
    public string? LastIntent { get; set; }
    public string? SearchQuery { get; set; }
    public Guid? SearchQueryMessageId { get; set; }
    public string ReplyLocale { get; set; } = "vi";
    public ConversationMemory Memory { get; set; } = new();
    public AssistantBookingProgress? BookingProgress { get; set; }
    public long? ActiveBookingId { get; set; }
    public Dictionary<string, SlotEvidence> SlotEvidence { get; set; } = [];
    public JsonObject InferredCandidates { get; set; } = new();
    public int StateSchemaVersion { get; set; } = 3;
    [JsonExtensionData]
    public Dictionary<string, JsonElement>? ExtensionData { get; set; }
}
// Conversational proposals only. These slots do not create a draft or booking.
public sealed class AssistantBookingProgress
{
    public long VehicleId { get; set; }
    public string? PickupDate { get; set; }
    public string? ReturnDate { get; set; }
    public string? PickupTime { get; set; }
    public string? ReturnTime { get; set; }
    public string? PickupMode { get; set; }
    public string? PickupAddress { get; set; }
    public decimal? PickupLatitude { get; set; }
    public decimal? PickupLongitude { get; set; }
    public string? ReturnAddress { get; set; }
    public decimal? ReturnLatitude { get; set; }
    public decimal? ReturnLongitude { get; set; }
    public string? PromoCode { get; set; }
    public Dictionary<string, SlotEvidence> Evidence { get; set; } = [];
    public string? Issue { get; set; }
    public string? ProposedTime { get; set; }
    public string? ProposedReturnDate { get; set; }
}
public sealed record SlotEvidence(string Origin, string Confirmation, Guid? SourceMessageId,
    long? SourceTurnSequence, string? EvidenceText, DateTime UpdatedAt, string? Precision = null);
public record ShownVehicle(int Idx, long Id, decimal PricePerDay, string? Name = null);
public sealed class ConversationMemory
{
    public string? Topic { get; set; }
    public string? PendingQuestion { get; set; }
    public Guid? SourceMessageId { get; set; }
    public List<PendingInputField> BlockedFields { get; set; } = [];
    public List<PendingConversationTopic> UnresolvedTopics { get; set; } = [];
}
public record PendingInputField(string Field, string Reason, Guid SourceMessageId);
public record PendingConversationTopic(string Key, string? CountryHint, Guid SourceMessageId);
public record ToolEnvelope(bool Ok, string Status, JsonElement Data, JsonObject AppliedFilters,
    IReadOnlyList<object> Relaxations, IReadOnlyList<string> Unmet, string? Hint = null)
{
    public static ToolEnvelope Success(object data, string status = "ok") =>
        new(true, status, JsonSerializer.SerializeToElement(data, AgentJson.Options), new(), [], []);
    public static ToolEnvelope Error(string hint) => new(false, "error", JsonSerializer.SerializeToElement(new { }), new(), [], [], hint);
}
public record AgentToolSchema(string Name, string Description, JsonElement Parameters);
public record AgentCall(string Id, string Name, JsonElement Args);
public record AgentScratch(string CallId, string Tool, JsonElement Args, ToolEnvelope Result);
public record AgentStepRequest(string Now, string UserRole, object State, IReadOnlyList<AssistantHistoryItem> Messages,
    IReadOnlyList<AgentScratch> Scratchpad, IReadOnlyList<AgentToolSchema> Tools, int Iteration, bool ForceFinal,
    IReadOnlyList<string> GroundingKeys)
{
    public string ReplyLocale { get; init; } = "vi";
    public AgentRepairFeedback? RepairFeedback { get; init; }
}
public record AgentRepairFeedback(string ReasonCode, IReadOnlyList<string> RejectedKeys, string Instruction);
public sealed class AgentStep
{
    public string Type { get; set; } = string.Empty;
    public List<AgentCall> Calls { get; set; } = [];
    public string? Content { get; set; }
    public List<AssistantSourceReference> Sources { get; set; } = [];
    public bool SuggestHandoff { get; set; }
    public string? Model { get; set; }
    public int Tokens { get; set; }
}
public record AssistantBlock(string Type, JsonElement Data);

[JsonUnmappedMemberHandling(JsonUnmappedMemberHandling.Disallow)]
public sealed class DraftSlots
{
    public DateTimeOffset? StartAt { get; set; }
    public DateTimeOffset? EndAt { get; set; }
    public long? VehicleId { get; set; }
    public string? PickupMode { get; set; }
    public string? PickupAddress { get; set; }
    public decimal? PickupLatitude { get; set; }
    public decimal? PickupLongitude { get; set; }
    public string? ReturnAddress { get; set; }
    public decimal? ReturnLatitude { get; set; }
    public decimal? ReturnLongitude { get; set; }
    public string? PromoCode { get; set; }
    public string? CustomerNote { get; set; }
}
public record AssistantQuote(string QuoteId, long VehicleId, DateTimeOffset StartAt, DateTimeOffset EndAt,
    decimal Rental, decimal RentalDiscount, decimal PromotionDiscount, decimal Total, decimal Deposit,
    decimal SecurityDeposit, decimal? DeliveryFee, DateTime ExpiresAt)
{
    public string? TermsFingerprint { get; init; }
    public DateTime? ObservedAt { get; init; }
    public decimal? DeliveryDistanceKm { get; init; }
}
public record DraftResponse(Guid DraftId, int Version, string Status, DraftSlots Slots, IReadOnlyList<string> Missing,
    AssistantQuote? Quote, decimal? PreviousTotal, string? ConfirmToken, long? BookingId, DateTime ExpiresAt);
public record PatchDraftRequest(int Version, JsonElement Patch);
public record ConfirmActionRequest(bool AcceptPriceChange = false);
public record ConfirmActionResponse(string Status, long? BookingId = null, string? BookingCode = null,
    object? Payment = null, DraftResponse? Draft = null, string? Message = null);

public interface IAssistantAgentClient { Task<AgentStep> StepAsync(AgentStepRequest request, CancellationToken ct); }
public interface IAgentOrchestrator
{
    Task<AssistantAnswer> RunAsync(Guid conversationId, Guid messageId, long userId,
        IReadOnlyList<AssistantHistoryItem> history, CancellationToken ct);
}
public interface IAssistantEvents
{
    Task PublishAsync(long userId, Guid conversationId, string status, CancellationToken ct);
}
public static class AgentJson
{
    public static readonly JsonSerializerOptions Options = new(JsonSerializerDefaults.Web);
}
