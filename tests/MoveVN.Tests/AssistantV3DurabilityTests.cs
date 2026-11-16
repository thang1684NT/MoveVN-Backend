using System.Linq.Expressions;
using System.Text.Json;
using System.Text.Json.Nodes;
using System.Text.Json.Serialization;
using FluentAssertions;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.Logging.Abstractions;
using MoveVN.Application.Common.Exceptions;
using MoveVN.Application.Modules.Assistant;
using MoveVN.Domain.Entities;
using MoveVN.Infrastructure.Persistence.Mongo;
using MoveVN.Infrastructure.Services.Assistant;

namespace MoveVN.Tests;

// These tests use isolated PostgreSQL schemas and actual Mongo replica-set transactions.
public sealed class AssistantV3DurabilityTests
{
    [Fact]
    public void One_paid_booking_cannot_validate_a_claim_that_all_queried_bookings_are_paid()
    {
        var facts = new List<AssistantToolResult> {
            new("payments.status", JsonSerializer.SerializeToElement(new { bookingId = 41, status = new { isConfirmed = true } })),
            new("payments.status", JsonSerializer.SerializeToElement(new { bookingId = 42, status = new { isConfirmed = false } }))
        };
        var answer = new AssistantAnswer("Cả hai đơn đều đã thanh toán thành công.", [], facts, []);
        var verified = AssistantBusinessNarrativeGuard.Apply(answer, facts);
        verified.Content.Should().NotContain("Cả hai đơn đều đã thanh toán thành công");
    }

    [AssistantPostgresFact]
    public async Task Committed_final_batch_stays_projecting_until_mongo_recovers()
    {
        await using var fixture = await AssistantTestFixture.CreateAsync(true);
        var conversation = await fixture.Service().CreateAsync(1, default);
        var sent = await fixture.Service().SendAsync(conversation.Id, 1, new(Guid.NewGuid(), "Rental requirements?"), default);
        var faults = new ProjectionFault(fixture.Documents) { Enabled = true, ShouldFail = changes => HasMessageStatus(changes, "Completed") };
        fixture.Documents = faults;

        await fixture.Processor().ProcessMessageAsync(sent.Id, default);
        (await fixture.Db.AssistantOperationReceipts.AsNoTracking().SingleAsync(x => x.OperationId == sent.Id)).Status.Should().Be("Committed");
        (await fixture.Documents.ReadAsync<AssistantMessage>(x => x.Id == sent.Id, default)).Single().Status.Should().Be("Processing");
        var pending = await fixture.Service().GetMessageAsync(conversation.Id, sent.Id, 1, default);
        pending.Status.Should().Be("Processing"); pending.Phase.Should().Be("Projecting");
        pending.ProjectionStatus.Should().Be("Pending"); pending.Answer.Should().BeNull();
        faults.Failures.Should().BeGreaterThanOrEqualTo(3);

        faults.Enabled = false;
        await fixture.Session().SweepAsync(default);
        var completed = await fixture.Service().GetMessageAsync(conversation.Id, sent.Id, 1, default);
        completed.Status.Should().Be("Completed"); completed.Answer!.Outcome.Should().Be("answered");
        (await fixture.Db.AssistantSyncEvents.CountAsync()).Should().Be(0);
        await fixture.Processor().ProcessMessageAsync(sent.Id, default);
        (await fixture.Service().HistoryAsync(conversation.Id, 1, false, 1, 50, default)).Items.Count(x => x.Role == "assistant").Should().Be(1);
    }

    [AssistantPostgresFact]
    public async Task Unapplied_state_batch_blocks_processing_and_recovers_before_tools_run()
    {
        await using var fixture = await AssistantTestFixture.CreateAsync(true);
        var conversation = await fixture.Service().CreateAsync(1, default);
        var sent = await fixture.Service().SendAsync(conversation.Id, 1, new(Guid.NewGuid(), "Tìm ô tô tại Đà Nẵng"), default);
        var faults = new ProjectionFault(fixture.Documents) { Enabled = true, ShouldFail = changes => changes.Any(change =>
            change.Collection == MongoAssistantDocuments.Collection(typeof(AssistantConversation)) && JsonDocument.Parse(change.Json).RootElement.GetProperty("StateVersion").GetInt32() == 1) };
        fixture.Documents = faults;
        var session = fixture.Session();
        await using (var transaction = await session.BeginAsync(default))
        {
            var row = await session.SingleAsync<AssistantConversation>(x => x.Id == conversation.Id, default);
            row.StateVersion = 1; row.StateJson = """{"activeFilters":{"province":"Đà Nẵng"}}""";
            await transaction.CommitAsync(default);
        }
        var provider = new ToolProvider();
        var processor = Processor(fixture, provider);
        var blocked = () => processor.ProcessMessageAsync(sent.Id, default);
        (await blocked.Should().ThrowAsync<AssistantProviderException>()).Which.Code.Should().Be("AI_STATE_SYNC_PENDING");
        provider.ToolCalls.Should().Be(0); provider.Plans.Should().Be(0);
        (await fixture.Documents.ReadAsync<AssistantConversation>(x => x.Id == conversation.Id, default)).Single().StateVersion.Should().Be(0);

        faults.Enabled = false;
        provider.BeforeTool = async () => (await fixture.Documents.SnapshotAsync(conversation.Id, default))!.Conversation.StateVersion.Should().Be(1);
        await Processor(fixture, provider).ProcessMessageAsync(sent.Id, default);
        provider.ToolCalls.Should().Be(1);
        (await fixture.Service().GetMessageAsync(conversation.Id, sent.Id, 1, default)).Status.Should().Be("Completed");
    }

    [AssistantPostgresFact]
    public async Task Stale_attempt_state_or_draft_cannot_write_context()
    {
        foreach (var reason in new[] { "attempt", "state", "draft" })
        {
            await using var fixture = await AssistantTestFixture.CreateAsync(true);
            var conversation = await fixture.Service().CreateAsync(1, default);
            var sent = await fixture.Service().SendAsync(conversation.Id, 1, new(Guid.NewGuid(), "hello"), default);
            var attempt = Guid.NewGuid();
            var receipt = await fixture.Db.AssistantOperationReceipts.SingleAsync(x => x.OperationId == sent.Id);
            receipt.Status = "Processing"; receipt.AttemptId = attempt;
            receipt.LeaseUntil = DateTime.UtcNow.AddSeconds(60); receipt.DeadlineAt = DateTime.UtcNow.AddSeconds(60);
            await fixture.Db.SaveChangesAsync();
            if (reason == "state")
            {
                var update = fixture.Session();
                await using var transaction = await update.BeginAsync(default);
                var row = await update.SingleAsync<AssistantConversation>(x => x.Id == conversation.Id, default);
                row.StateVersion = 2; await transaction.CommitAsync(default);
            }
            if (reason == "draft") await fixture.Documents.ApplyAsync(0, [MongoAssistantDocuments.Change(new AssistantBookingDraft { ConversationId = conversation.Id, UserId = 1, Version = 5 })], default);

            using var turn = new AssistantTurnExecution(sent.Id, conversation.Id, 1, reason == "attempt" ? Guid.NewGuid() : attempt,
                receipt.TurnSequence, DateTime.UtcNow, DateTime.UtcNow.AddSeconds(60), 0, reason == "draft" ? 4 : null, 0);
            var store = new ConversationContextStore(fixture.Db, fixture.Session());
            var state = await store.LoadAsync(conversation.Id, 1, default);
            state.LastIntent = "must-never-be-written";
            var write = () => store.SaveAsync(conversation.Id, 1, state, default);
            (await write.Should().ThrowAsync<AssistantProviderException>()).Which.Code.Should().Be(reason == "attempt" ? "AI_STALE_ATTEMPT" : "AI_STALE_CONTEXT");
            var unchanged = (await fixture.Documents.ReadAsync<AssistantConversation>(x => x.Id == conversation.Id, default)).Single();
            unchanged.StateJson.Should().NotContain("must-never-be-written");
        }
    }

    [AssistantPostgresFact]
    public async Task Compatible_writer_preserves_v3_routing_and_slot_provenance()
    {
        await using var fixture = await AssistantTestFixture.CreateAsync(true);
        var conversation = await fixture.Service().CreateAsync(1, default);
        var row = (await fixture.Documents.ReadAsync<AssistantConversation>(x => x.Id == conversation.Id, default)).Single();
        var source = Guid.NewGuid();
        var state = new ConversationState { ActiveFilters = new JsonObject { ["province"] = "Đà Nẵng" }, LastIntent = "vehicles.search",
            SlotEvidence = new() { ["province"] = new("explicit", "confirmed", source, 7, "Đà Nẵng", DateTime.UtcNow) },
            ExtensionData = new() { ["futureV4"] = JsonSerializer.SerializeToElement(new { retained = true }) } };
        row.AssignedVariant = "v3"; row.NextTurnSequence = 12; row.StateJson = JsonSerializer.Serialize(state, AgentJson.Options);
        await fixture.Documents.ApplyAsync(500, [MongoAssistantDocuments.Change(row)], default);

        var compatible = JsonSerializer.Deserialize<CompatibleV2State>(row.StateJson, AgentJson.Options)!;
        compatible.LastIntent = "compatibility-write";
        var legacyPayload = JsonSerializer.Serialize(new { row.Id, row.UserId, row.Status, row.TicketId, StateJson = JsonSerializer.Serialize(compatible, AgentJson.Options), row.StateVersion, row.CreatedAt });
        await fixture.Documents.ApplyAsync(501, [new(MongoAssistantDocuments.Collection(typeof(AssistantConversation)), legacyPayload)], default);

        var reread = (await fixture.Documents.ReadAsync<AssistantConversation>(x => x.Id == conversation.Id, default)).Single();
        reread.AssignedVariant.Should().Be("v3"); reread.NextTurnSequence.Should().Be(12);
        var restored = await new ConversationContextStore(fixture.Db, fixture.Session()).LoadAsync(conversation.Id, 1, default);
        restored.ActiveFilters["province"]!.GetValue<string>().Should().Be("Đà Nẵng");
        restored.SlotEvidence["province"].SourceMessageId.Should().Be(source);
        restored.ExtensionData!["futureV4"].GetProperty("retained").GetBoolean().Should().BeTrue();
    }

    [AssistantPostgresFact]
    public async Task Legacy_filter_changes_cannot_reuse_confirmed_evidence_or_an_old_quote()
    {
        foreach (var retainOldEvidence in new[] { false, true })
        {
            await using var fixture = await AssistantTestFixture.CreateAsync(true);
            var conversation = await fixture.Service().CreateAsync(1, default);
            var row = (await fixture.Documents.ReadAsync<AssistantConversation>(x => x.Id == conversation.Id, default)).Single();
            var oldState = new ConversationState { ActiveFilters = new JsonObject { ["province"] = "Đà Nẵng" },
                FocusVehicleId = 7, ShownVehicles = [new(1, 7, 300000)],
                SlotEvidence = new() { ["province"] = new("explicit", "confirmed", Guid.NewGuid(), 7, "Đà Nẵng", DateTime.UtcNow) } };
            row.StateJson = JsonSerializer.Serialize(oldState, AgentJson.Options);
            var start = DateTimeOffset.UtcNow.AddDays(5);
            var quote = new AssistantQuote("verified-old-quote", 7, start, start.AddDays(1), 300000, 0, 0, 300000, 60000, 0, 0, DateTime.UtcNow.AddMinutes(10));
            var draft = new AssistantBookingDraft { ConversationId = conversation.Id, UserId = 1, Version = 5, Status = "AwaitingConfirm", QuoteJson = JsonSerializer.Serialize(quote, AgentJson.Options) };
            await fixture.Documents.ApplyAsync(500, [MongoAssistantDocuments.Change(row), MongoAssistantDocuments.Change(draft)], default);

            var legacyState = JsonNode.Parse(row.StateJson)!.AsObject();
            legacyState["activeFilters"]!["province"] = "Hà Nội";
            if (!retainOldEvidence) legacyState.Remove("slotEvidence");
            var legacyPayload = JsonSerializer.Serialize(new { row.Id, row.UserId, row.Status, row.TicketId, StateJson = legacyState.ToJsonString(), row.StateVersion, row.CreatedAt });
            await fixture.Documents.ApplyAsync(501, [new(MongoAssistantDocuments.Collection(typeof(AssistantConversation)), legacyPayload)], default);

            var snapshot = (await fixture.Documents.SnapshotAsync(conversation.Id, default))!;
            var restored = JsonSerializer.Deserialize<ConversationState>(snapshot.Conversation.StateJson, AgentJson.Options)!;
            restored.ActiveFilters["province"]!.GetValue<string>().Should().Be("Hà Nội");
            restored.SlotEvidence.Should().ContainKey("province");
            restored.SlotEvidence["province"].Origin.Should().Be("legacy_unknown");
            restored.SlotEvidence["province"].Confirmation.Should().NotBeEquivalentTo("confirmed");
            restored.FocusVehicleId.Should().BeNull(); restored.ShownVehicles.Should().BeEmpty();
            snapshot.Draft!.Version.Should().Be(6); snapshot.Draft.QuoteJson.Should().BeNull();
            snapshot.Draft.Status.Should().NotBe("AwaitingConfirm");
        }
    }

    [AssistantPostgresFact]
    public async Task Fresh_explicit_reducer_evidence_survives_projection_of_changed_filters()
    {
        await using var fixture = await AssistantTestFixture.CreateAsync(true);
        var conversation = await fixture.Service().CreateAsync(1, default);
        var row = (await fixture.Documents.ReadAsync<AssistantConversation>(x => x.Id == conversation.Id, default)).Single();
        var oldSource = Guid.NewGuid();
        var state = new ConversationState { ActiveFilters = new JsonObject { ["province"] = "Đà Nẵng" },
            SlotEvidence = new() { ["province"] = new("explicit", "confirmed", oldSource, 7, "Đà Nẵng", DateTime.UtcNow) } };
        row.StateJson = JsonSerializer.Serialize(state, AgentJson.Options);
        await fixture.Documents.ApplyAsync(500, [MongoAssistantDocuments.Change(row)], default);
        var newSource = Guid.NewGuid();
        state.ActiveFilters["province"] = "Hà Nội";
        state.SlotEvidence["province"] = new("explicit", "confirmed", newSource, 8, "Hà Nội", DateTime.UtcNow.AddSeconds(1));
        row.StateJson = JsonSerializer.Serialize(state, AgentJson.Options);
        await fixture.Documents.ApplyAsync(501, [MongoAssistantDocuments.Change(row)], default);
        var reread = (await fixture.Documents.SnapshotAsync(conversation.Id, default))!;
        var restored = JsonSerializer.Deserialize<ConversationState>(reread.Conversation.StateJson, AgentJson.Options)!;
        restored.SlotEvidence["province"].Origin.Should().Be("explicit");
        restored.SlotEvidence["province"].Confirmation.Should().Be("confirmed");
        restored.SlotEvidence["province"].SourceMessageId.Should().Be(newSource);
    }

    [AssistantPostgresFact]
    public async Task Completed_generation_does_not_mean_the_booking_is_paid()
    {
        await using var fixture = await AssistantTestFixture.CreateAsync(true);
        var conversation = await fixture.Service().CreateAsync(1, default);
        var sent = await fixture.Service().SendAsync(conversation.Id, 1, new(Guid.NewGuid(), "Kiểm tra thanh toán đơn của tôi"), default);
        await Processor(fixture, agent: new PaymentAgent(false)).ProcessMessageAsync(sent.Id, default);
        var result = await fixture.Service().GetMessageAsync(conversation.Id, sent.Id, 1, default);
        result.Status.Should().Be("Completed");
        result.Answer!.Cards.Single().Data.GetProperty("status").GetProperty("isConfirmed").GetBoolean().Should().BeFalse();
        result.Answer.Content.Should().NotContain("đã thanh toán thành công");
    }

    [AssistantPostgresFact]
    public async Task Pending_payment_cannot_become_a_paid_claim_in_generated_prose()
    {
        await using var fixture = await AssistantTestFixture.CreateAsync(true);
        var conversation = await fixture.Service().CreateAsync(1, default);
        var sent = await fixture.Service().SendAsync(conversation.Id, 1, new(Guid.NewGuid(), "Kiểm tra thanh toán đơn của tôi"), default);
        await Processor(fixture, agent: new PaymentAgent(true)).ProcessMessageAsync(sent.Id, default);
        var result = await fixture.Service().GetMessageAsync(conversation.Id, sent.Id, 1, default);
        result.Status.Should().Be("Completed");
        result.Answer!.Content.Should().NotContain("đã thanh toán thành công");
        result.Answer.Cards.Single().Data.GetProperty("status").GetProperty("isConfirmed").GetBoolean().Should().BeFalse();
    }

    [AssistantPostgresFact]
    public async Task Admission_accepts_a_short_social_followup_and_processing_stays_fifo()
    {
        await using var fixture = await AssistantTestFixture.CreateAsync(true);
        var conversation = await fixture.Service().CreateAsync(1, default);
        var first = await fixture.Service().SendAsync(conversation.Id, 1, new(Guid.NewGuid(), "Tìm ô tô tại Đà Nẵng"), default);
        var tooExpensive = () => fixture.Service().SendAsync(conversation.Id, 1, new(Guid.NewGuid(), "Tìm thêm xe ở Hội An"), default);
        (await tooExpensive.Should().ThrowAsync<AppException>()).Which.ErrorCode.Code.Should().Be("AI_QUEUE_DEADLINE_EXCEEDED");
        var second = await fixture.Service().SendAsync(conversation.Id, 1, new(Guid.NewGuid(), "hello"), default);
        second.TurnSequence.Should().Be(first.TurnSequence + 1);
        var provider = new ToolProvider();
        await Processor(fixture, provider).ProcessMessageAsync(second.Id, default);
        provider.Plans.Should().Be(0);
        (await fixture.Service().GetMessageAsync(conversation.Id, second.Id, 1, default)).Status.Should().Be("Queued");
        await Processor(fixture, provider).ProcessMessageAsync(first.Id, default);
        await Processor(fixture, provider).ProcessMessageAsync(second.Id, default);
        var completed = await fixture.Service().GetMessageAsync(conversation.Id, second.Id, 1, default);
        completed.Status.Should().Be("Completed"); completed.Answer!.Outcome.Should().Be("small_talk");
        provider.ToolCalls.Should().Be(1);
    }

    private static AssistantProcessor Processor(AssistantTestFixture fixture, ToolProvider? provider = null, IAgentOrchestrator? agent = null) =>
        new(fixture.Db, fixture.Session(), provider ?? (IAssistantAiClient)fixture.Provider, provider ?? (IAssistantRetrievalClient)fixture.Provider,
            provider ?? (IAssistantTools)fixture.Provider, fixture.Notifications, NullLogger<AssistantProcessor>.Instance,
            new ConfigurationBuilder().AddInMemoryCollection(new Dictionary<string, string?> { ["Assistant:Mode"] = agent == null ? "legacy" : "agent" }).Build(), agent);

    private static bool HasMessageStatus(IReadOnlyList<AssistantDocumentChange> changes, string status)
    {
        foreach (var change in changes.Where(x => x.Collection == MongoAssistantDocuments.Collection(typeof(AssistantMessage))))
        {
            using var document = JsonDocument.Parse(change.Json);
            if (document.RootElement.GetProperty("Status").GetString() == status) return true;
        }
        return false;
    }

    private sealed class ProjectionFault(IAssistantDocuments inner) : IAssistantDocuments
    {
        public bool Enabled { get; set; }
        public int Failures { get; private set; }
        public Func<IReadOnlyList<AssistantDocumentChange>, bool> ShouldFail { get; init; } = _ => true;
        public Task<List<T>> ReadAsync<T>(Expression<Func<T, bool>> filter, CancellationToken ct, AssistantReadOptions? options = null) where T : class => inner.ReadAsync(filter, ct, options);
        public Task<int> CountAsync<T>(Expression<Func<T, bool>> filter, CancellationToken ct) where T : class => inner.CountAsync(filter, ct);
        public Task<AssistantConversationSnapshot?> SnapshotAsync(Guid id, CancellationToken ct) => inner.SnapshotAsync(id, ct);
        public Task ApplyAsync(long sequence, IReadOnlyList<AssistantDocumentChange> changes, CancellationToken ct)
        {
            if (Enabled && ShouldFail(changes)) { Failures++; throw new IOException("Injected projection failure after SQL commit"); }
            return inner.ApplyAsync(sequence, changes, ct);
        }
    }

    private sealed class ToolProvider : IAssistantAiClient, IAssistantRetrievalClient, IAssistantTools
    {
        public int Plans { get; private set; }
        public int ToolCalls { get; private set; }
        public Func<Task>? BeforeTool { get; set; }
        public Task<AssistantPlan> PlanAsync(IReadOnlyList<AssistantHistoryItem> history, CancellationToken ct)
        { Plans++; return Task.FromResult(new AssistantPlan(history.Last().Content, [new("vehicles.search", JsonSerializer.SerializeToElement(new { }))])); }
        public Task<AssistantCompletion> CompleteAsync(AssistantGenerationRequest request, CancellationToken ct) => Task.FromResult(new AssistantCompletion("Mình đã tra cứu các xe phù hợp.", [], false));
        public Task<IReadOnlyList<AssistantRetrievalHit>> RetrieveAsync(string query, CancellationToken ct) => Task.FromResult<IReadOnlyList<AssistantRetrievalHit>>([]);
        public async Task<AssistantToolResult> ExecuteAsync(long userId, AssistantToolCall call, CancellationToken ct)
        { ToolCalls++; if (BeforeTool != null) await BeforeTool(); return new(call.Name, JsonSerializer.SerializeToElement(new { items = Array.Empty<object>() })); }
    }

    private sealed class PaymentAgent(bool wrongClaim) : IAgentOrchestrator
    {
        public Task<AssistantAnswer> RunAsync(Guid conversationId, Guid messageId, long userId, IReadOnlyList<AssistantHistoryItem> history, CancellationToken ct) =>
            Task.FromResult(new AssistantAnswer(wrongClaim ? "Đơn của bạn đã thanh toán thành công." : "Chưa ghi nhận thanh toán; bạn có thể kiểm tra lại sau.", [],
                [new("payments.status", JsonSerializer.SerializeToElement(new { bookingId = 41, status = new { isConfirmed = false, message = "Chưa ghi nhận thanh toán" } }))], []));
    }

    private sealed class CompatibleV2State
    {
        public JsonObject ActiveFilters { get; set; } = new();
        public List<ShownVehicle> ShownVehicles { get; set; } = [];
        public long? FocusVehicleId { get; set; }
        public string? LastIntent { get; set; }
        [JsonExtensionData] public Dictionary<string, JsonElement>? ExtensionData { get; set; }
    }
}
