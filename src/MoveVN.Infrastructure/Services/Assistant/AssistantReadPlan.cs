using System.Text.Json;
using System.Text.Json.Nodes;
using MoveVN.Application.Modules.Assistant;

namespace MoveVN.Infrastructure.Services.Assistant;

// Reuse the semantic understanding already performed for this exact turn.
// This grants no filter/mutation authority: the reducer and tool registry still own those checks.
public static class AssistantReadPlan
{
    public static void Observe(AssistantTurnExecution? turn, IReadOnlyList<AssistantHistoryItem> history, JsonObject result)
    {
        if (turn is null) return;
        turn.UnderstoodSearchMessageId = null;
        if (history.Count == 0 || history[^1].Role != "user" || history[^1].MessageId != turn.MessageId
            || result["action"]?.ToString() != "SEARCH_CARS"
            || result["needs_clarification"] is not JsonValue clarification || !clarification.TryGetValue<bool>(out var needsClarification) || needsClarification
            || result["confidence"] is not JsonValue confidenceValue || !confidenceValue.TryGetValue<double>(out var confidence)
            || !double.IsFinite(confidence) || confidence < .9
            || result["missing_required_information"] is not JsonArray { Count: 0 }) return;
        turn.UnderstoodSearchMessageId = turn.MessageId;
    }

    public static AgentStep? Prepare(AssistantTurnExecution? turn, ConversationState state, IReadOnlyList<AgentToolSchema> schemas,
        Guid conversationId, Guid messageId, long userId)
    {
        if (turn is null || !turn.IsV3 || turn.V3Disabled || turn.UnderstoodSearchMessageId != messageId
            || turn.MessageId != messageId || turn.ConversationId != conversationId || turn.UserId != userId
            || state.Memory.BlockedFields.Count > 0 || state.Memory.UnresolvedTopics.Count > 0
            || !schemas.Any(schema => schema.Name == "vehicles.search")) return null;
        return new AgentStep { Type = "tool_calls", Calls = [new($"understood-{messageId:N}", "vehicles.search", JsonSerializer.SerializeToElement(new { }))] };
    }
}
