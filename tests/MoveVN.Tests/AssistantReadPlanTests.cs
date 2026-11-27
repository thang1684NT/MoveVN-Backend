using System.Text.Json.Nodes;
using MoveVN.Application.Modules.Assistant;
using MoveVN.Infrastructure.Services.Assistant;

namespace MoveVN.Tests;

public class AssistantReadPlanTests
{
    private static AssistantTurnExecution Turn() => new(Guid.NewGuid(), Guid.NewGuid(), 1, Guid.NewGuid(), 1,
        DateTime.UtcNow, DateTime.UtcNow.AddSeconds(60), 0, null, 0) { IsV3 = true };
    private static JsonObject Search() => JsonNode.Parse("""{"action":"SEARCH_CARS","confidence":0.99,"needs_clarification":false,"missing_required_information":[]}""")!.AsObject();
    private static void Observe(AssistantTurnExecution turn, JsonObject? interpretation = null) => AssistantReadPlan.Observe(turn,
        [new("user", "Find a car") { MessageId = turn.MessageId }], interpretation ?? Search());
    private static AgentStep? Prepare(AssistantTurnExecution turn, ConversationState? state = null) => AssistantReadPlan.Prepare(turn,
        state ?? new(), ToolRegistry.Schemas("Customer"), turn.ConversationId, turn.MessageId, turn.UserId);

    [Fact]
    public void Valid_current_semantic_understanding_prepares_only_a_read_and_does_not_grant_filter_authority()
    {
        using var turn = Turn();
        var interpretation = Search();
        interpretation["context_updates"] = new JsonObject { ["userId"] = 999, ["priceTo"] = 1 };
        Observe(turn, interpretation);
        var plan = Prepare(turn)!;
        Assert.Equal("vehicles.search", Assert.Single(plan.Calls).Name);
        Assert.False(ToolRegistry.IsMutation(plan.Calls[0].Name));
        Assert.Equal("{}", plan.Calls[0].Args.GetRawText());
        ToolRegistry.Validate(plan.Calls[0].Args, ToolRegistry.Schemas("Customer").Single(schema => schema.Name == "vehicles.search").Parameters);
    }

    [Theory]
    [InlineData("CREATE_BOOKING")]
    [InlineData("CANCEL_BOOKING")]
    [InlineData("SEARCH_POLICY")]
    [InlineData("ASK_CLARIFICATION")]
    [InlineData("GET_CAR_DETAILS")]
    public void Other_requests_keep_full_agent_planning(string action)
    {
        using var turn = Turn();
        var interpretation = Search(); interpretation["action"] = action;
        Observe(turn, interpretation);
        Assert.Null(Prepare(turn));
    }

    [Theory]
    [InlineData("confidence", "0.5")]
    [InlineData("confidence", "null")]
    [InlineData("needs_clarification", "true")]
    [InlineData("missing_required_information", "[\"start_date\"]")]
    public void Ambiguity_and_incomplete_interpretations_keep_full_planning(string field, string json)
    {
        using var turn = Turn();
        var interpretation = Search(); interpretation[field] = JsonNode.Parse(json);
        Observe(turn, interpretation);
        Assert.Null(Prepare(turn));
    }

    [Fact]
    public void Pending_topics_blocked_fields_and_a_disabled_variant_keep_full_planning()
    {
        using var turn = Turn(); Observe(turn);
        Assert.Null(Prepare(turn, new() { Memory = new() { BlockedFields = [new("priceTo", "currency", turn.MessageId)] } }));
        Assert.Null(Prepare(turn, new() { Memory = new() { UnresolvedTopics = [new("foreign_documents", "US", turn.MessageId)] } }));
        turn.V3Disabled = true;
        Assert.Null(Prepare(turn));
    }

    [Fact]
    public void A_plan_cannot_be_reused_for_another_message_user_conversation_or_failed_understanding()
    {
        using var turn = Turn(); Observe(turn);
        Assert.Null(AssistantReadPlan.Prepare(turn, new(), ToolRegistry.Schemas("Customer"), turn.ConversationId, Guid.NewGuid(), 1));
        Assert.Null(AssistantReadPlan.Prepare(turn, new(), ToolRegistry.Schemas("Customer"), Guid.NewGuid(), turn.MessageId, 1));
        Assert.Null(AssistantReadPlan.Prepare(turn, new(), ToolRegistry.Schemas("Customer"), turn.ConversationId, turn.MessageId, 2));
        AssistantReadPlan.Observe(turn, [new("user", "Old message") { MessageId = Guid.NewGuid() }], Search());
        Assert.Null(Prepare(turn));
    }
}
