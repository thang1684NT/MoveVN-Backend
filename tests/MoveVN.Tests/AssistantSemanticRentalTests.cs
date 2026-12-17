using System.Text.Json;
using System.Text.Json.Nodes;
using Microsoft.Extensions.Logging.Abstractions;
using Microsoft.Extensions.Logging;
using MoveVN.Application.Modules.Assistant;
using MoveVN.Infrastructure.Services.Assistant;

namespace MoveVN.Tests;

public class AssistantSemanticRentalTests
{
    private static readonly DateTime Accepted = new(2026, 12, 5, 0, 0, 0, DateTimeKind.Utc);
    private static ConversationState State() => new() { FocusVehicleId = 24, SelectedVehicle = new(24, "Lexus NX"), ReplyLocale = "vi" };
    private static JsonElement Patch(string text, params (string Key, string? Value)[] fields) =>
        JsonSerializer.SerializeToElement(fields.ToDictionary(field => field.Key, field => new { value = field.Value, evidence = text }));
    private static void Apply(ConversationState state, string text, params (string Key, string? Value)[] fields) =>
        AssistantRentalUnderstanding.Apply(state, Patch(text, fields), text, Guid.NewGuid(), 1, Accepted);

    [Theory]
    [InlineData("Tạo lịch đặt xe 8h 6/12 tới 8h 7/12")]
    [InlineData("Tôi muốn nhận xe 8 giờ ngày 6/12 và trả xe 8 giờ 7/12")]
    [InlineData("Ngày 6 tháng 12 tới ngày 7/12/2026, cả hai lúc 8 giờ")]
    [InlineData("2026-12-06T08:00:00+07:00 đến 2026-12-07T08:00:00+07:00")]
    public void Model_understood_period_is_not_reparsed_by_regex_or_followed_by_a_stale_date_question(string text)
    {
        var state = State();
        AssistantConversationObligations.Observe(state, text, Guid.NewGuid(), 1, Accepted);
        state.Memory.BlockedFields.Add(new("dates", "date", Guid.NewGuid()));
        Apply(state, text, ("pickupDate", "2026-12-06"), ("returnDate", "2026-12-07"), ("pickupTime", "08:00"), ("returnTime", "08:00"));
        var progress = state.BookingProgress!;
        Assert.Equal("08:00", progress.ReturnTime);
        var answer = AssistantBookingContinuation.Answer(Detail(), AssistantBookingContinuation.ProgressPeriod(progress), "vi", progress);
        answer = AssistantConversationObligations.Complete(answer, state, "vi");
        Assert.Equal("2026-12-07T08:00:00+07:00", answer.RentalPeriod!.EndAt);
        Assert.DoesNotContain("ngày cụ thể", answer.Content);
        Assert.DoesNotContain("08:07", answer.Content);
    }

    [Fact]
    public void Sparse_edits_survive_persistence_policy_questions_and_vehicle_changes_without_resetting_the_trip()
    {
        var state = State();
        Apply(state, "nhận 6/12 8h trả 9/12 10h, tự đến nhận", ("pickupDate", "2026-12-06"), ("returnDate", "2026-12-09"),
            ("pickupTime", "08:00"), ("returnTime", "10:00"), ("pickupMode", "self_pickup"));
        state.LastIntent = "POLICY_QUERY";
        state = JsonSerializer.Deserialize<ConversationState>(JsonSerializer.Serialize(state, AgentJson.Options), AgentJson.Options)!;
        Assert.False(AssistantRentalUnderstanding.Apply(state, null, "xe này cần bằng gì", Guid.NewGuid(), 2, Accepted));
        Apply(state, "đổi ngày nhận sang 7/12", ("pickupDate", "2026-12-07"));
        AssistantVehicleSelection.Set(state, new(25, "Toyota Fortuner"));
        Assert.Equal(new AssistantRentalPeriod("2026-12-07T08:00:00+07:00", "2026-12-09T10:00:00+07:00"),
            AssistantBookingContinuation.ProgressPeriod(state.BookingProgress!));
        Assert.Equal(25, state.BookingProgress!.VehicleId);
        Assert.NotNull(AssistantRentalUnderstanding.DraftPatch(state));
        Apply(state, "bỏ giờ trả, để tôi chọn lại", ("returnTime", null));
        Assert.Equal("returnTime", AssistantBookingContinuation.PendingField(state.BookingProgress!));
        Assert.Null(AssistantRentalUnderstanding.DraftPatch(state));
    }

    [Fact]
    public void Search_defaults_never_become_confirmed_booking_clocks_and_clock_only_replies_can_precede_dates()
    {
        var state = State();
        state.ActiveFilters["startAt"] = "2026-12-06T08:00:00+07:00";
        state.ActiveFilters["endAt"] = "2026-12-07T08:00:00+07:00";
        state.SlotEvidence["startAt"] = new("user_provided", "Unconfirmed", null, null, "6/12", Accepted, "DateOnly");
        state.SlotEvidence["endAt"] = new("user_provided", "Unconfirmed", null, null, "7/12", Accepted, "DateOnly");
        Apply(state, "tôi tự đến nhận xe", ("pickupMode", "self_pickup"));
        Assert.Null(state.BookingProgress!.PickupTime);
        Assert.Null(AssistantRentalUnderstanding.DraftPatch(state));
        Apply(state, "nhận 9h trả 10h", ("pickupTime", "09:00"), ("returnTime", "10:00"));
        Assert.NotNull(AssistantRentalUnderstanding.DraftPatch(state));
        var empty = State();
        Apply(empty, "nhận 9h", ("pickupTime", "09:00"));
        Assert.Null(empty.ActiveFilters["startAt"]);
        Apply(empty, "nhận mai", ("pickupDate", "2026-12-06"));
        Assert.Equal("2026-12-06T09:00:00+07:00", empty.ActiveFilters["startAt"]!.ToString());
    }

    [Theory]
    [InlineData("pickupDate", "2026-02-30")]
    [InlineData("pickupTime", "25:00")]
    [InlineData("pickupMode", "teleport")]
    public void Malformed_or_unrelated_proposals_cannot_partially_change_state(string field, string value)
    {
        var state = State();
        Assert.Throws<AssistantProviderException>(() => Apply(state, "nhận 6/12", ("returnDate", "2026-12-07"), (field, value)));
        Assert.Null(state.BookingProgress);
        Assert.Throws<AssistantProviderException>(() => AssistantRentalUnderstanding.Apply(state,
            Patch("old quoted date", ("pickupDate", "2026-12-06")), "xe này cần bằng gì", Guid.NewGuid(), 2, Accepted));
    }

    [Theory]
    [InlineData("2026-12-04", "2026-12-07", "pastPickup")]
    [InlineData("2026-12-06", "2026-12-05", "returnDateBeforePickup")]
    public void Invalid_period_cannot_flow_into_availability_quote_or_draft(string start, string end, string issue)
    {
        var state = State();
        Apply(state, "customer period", ("pickupDate", start), ("returnDate", end), ("pickupTime", "08:00"),
            ("returnTime", "08:00"), ("pickupMode", "self_pickup"));
        Assert.Equal(issue, state.BookingProgress!.Issue);
        Assert.Null(state.ActiveFilters["startAt"]);
        Assert.Null(AssistantRentalUnderstanding.DraftPatch(state));
    }

    [Fact]
    public void Nlu_can_normalize_an_explicit_duration_but_cannot_invent_a_booking_clock()
    {
        var state = State();
        const string text = "nhận 6/12 trong 2 ngày";
        var updates = JsonNode.Parse("""{"start_date":"2026-12-06","end_date":"2026-12-08","start_time":"08:00"}""")!.AsObject();
        var proofs = new JsonObject();
        foreach (var key in updates.Select(item => item.Key)) proofs[key] = new JsonObject { ["origin"] = key == "start_date" ? "user_provided" : "inferred", ["evidence_text"] = text };
        AssistantRentalUnderstanding.Apply(state, AssistantRentalUnderstanding.FromNlu(updates, proofs), text, Guid.NewGuid(), 1, Accepted);
        Assert.Equal("2026-12-08", state.BookingProgress!.ReturnDate);
        Assert.Null(state.BookingProgress.PickupTime);
        Assert.Null(AssistantRentalUnderstanding.DraftPatch(state));
    }

    [Fact]
    public void Confirmed_customer_form_times_are_retained_when_chat_changes_only_the_date()
    {
        var state = State();
        state.ActiveFilters["startAt"] = "2026-12-06T09:00:00+07:00";
        state.ActiveFilters["endAt"] = "2026-12-08T10:00:00+07:00";
        foreach (var key in new[] { "startAt", "endAt" }) state.SlotEvidence[key] = new("CustomerForm", "Confirmed", null, null, null, Accepted, "DateTime");
        Apply(state, "đổi ngày nhận sang 7/12", ("pickupDate", "2026-12-07"));
        Assert.Equal("09:00", state.BookingProgress!.PickupTime);
        Assert.Equal("10:00", state.BookingProgress.ReturnTime);
        Assert.Equal("Confirmed", state.SlotEvidence["endAt"].Confirmation);
    }

    [Fact]
    public void Clearing_a_clock_also_clears_the_old_draft_instant_instead_of_reviving_it_in_the_form()
    {
        var state = State();
        Apply(state, "nhận 6/12 8h trả 7/12 10h", ("pickupDate", "2026-12-06"), ("returnDate", "2026-12-07"),
            ("pickupTime", "08:00"), ("returnTime", "10:00"));
        var slots = new DraftSlots { VehicleId = 24, StartAt = DateTimeOffset.Parse("2026-12-06T08:00:00+07:00"),
            EndAt = DateTimeOffset.Parse("2026-12-07T10:00:00+07:00"), PickupMode = "self_pickup" };
        var id = Guid.NewGuid();
        AssistantRentalUnderstanding.Apply(state, Patch("bỏ giờ trả", ("returnTime", null)), "bỏ giờ trả", id, 2, Accepted);
        AssistantRentalUnderstanding.SynchronizeExistingDraft(slots, state, id);
        Assert.NotNull(slots.StartAt);
        Assert.Null(slots.EndAt);
        Assert.Contains("endAt", BookingDraftService.Missing(slots));
        Assert.Equal("2026-12-07", AssistantBookingContinuation.ProgressPeriod(state.BookingProgress!)!.EndAt);
    }

    [Fact]
    public void Semantic_vehicle_references_are_limited_to_known_catalog_results()
    {
        var state = State(); state.ShownVehicles = [new(1, 24, 1000000, "Lexus NX"), new(2, 25, 700000, "Toyota Fortuner")];
        var proof = new JsonObject { ["focusVehicleId"] = new JsonObject { ["origin"] = "user_provided", ["evidence_text"] = "chiếc rẻ hơn vừa nãy" } };
        AssistantStateReducer.Apply(state, new JsonObject { ["focusVehicleId"] = 25 }, "cho xem chiếc rẻ hơn vừa nãy", evidence: proof);
        Assert.Equal(25, state.FocusVehicleId);
        AssistantStateReducer.Apply(state, new JsonObject { ["focusVehicleId"] = 99 }, "cho xem chiếc rẻ hơn vừa nãy", evidence: proof);
        Assert.Equal(25, state.FocusVehicleId);
    }

    [Fact]
    public void Tool_arguments_cannot_overwrite_a_semantically_accepted_clock_in_the_same_turn()
    {
        var state = State(); var id = Guid.NewGuid();
        AssistantRentalUnderstanding.Apply(state, Patch("nhận 6/12 8h trả 7/12 8h", ("pickupDate", "2026-12-06"),
            ("returnDate", "2026-12-07"), ("pickupTime", "08:00"), ("returnTime", "08:00")), "nhận 6/12 8h trả 7/12 8h", id, 1, Accepted);
        AssistantStateReducer.Apply(state, new JsonObject { ["endAt"] = "2026-12-07T08:07:00+07:00" }, "nhận 6/12 8h trả 7/12 8h", id, 1, acceptedAt: Accepted);
        Assert.Equal("2026-12-07T08:00:00+07:00", state.ActiveFilters["endAt"]!.ToString());
    }

    [Fact]
    public async Task Booking_reply_reaches_the_planner_once_and_returns_a_structured_period()
    {
        await using var fixture = await AssistantTestFixture.CreateAsync();
        var conversation = await fixture.Service().CreateAsync(1, default);
        var session = fixture.Session();
        var store = new ConversationContextStore(fixture.Db, session);
        // This fixture has no catalog DbSet. Script a known shown card and let
        // the model select it through the detail adapter, rather than a page view.
        await store.SaveAsync(conversation.Id, 1, new ConversationState { ShownVehicles = [new(1, 24, 1000000, "Lexus NX")] }, default);
        const string text = "Tạo lịch đặt xe 8h 6/12/2090 tới 8h 7/12/2090";
        var ai = new BookingClient(text);
        var message = await fixture.Service().SendAsync(conversation.Id, 1, new(Guid.NewGuid(), text), default);
        var logger = new TestLogger();
        await new AssistantProcessor(fixture.Db, session, ai, fixture.Provider, ai, fixture.Notifications,
            logger, contextStore: store).ProcessMessageAsync(message.Id, default);
        var result = await fixture.Service().GetMessageAsync(conversation.Id, message.Id, 1, default);
        Assert.True(result.Status == "Completed", "Status=" + result.Status + ", error=" + result.ErrorCode + ", log=" + logger.Warning);
        Assert.Equal(1, ai.Plans);
        Assert.Equal("2090-12-07T08:00:00+07:00", result.Answer!.RentalPeriod!.EndAt);
        Assert.True(result.Answer.RentalPeriodIsSnapshot);
        Assert.DoesNotContain("ngày cụ thể", result.Answer.Content);
    }

    private static AssistantToolResult Detail() => new("vehicles.detail", JsonSerializer.SerializeToElement(new { id = 24, brandName = "Lexus", modelName = "NX" }));

    [Theory]
    [InlineData("Pending", "chờ chủ xe duyệt")]
    [InlineData("Approved", "thanh toán đặt cọc")]
    [InlineData("DepositPaid", "chữ ký hai bên")]
    [InlineData("InProgress", "chuyến thuê đang diễn ra")]
    [InlineData("Completed", "đã hoàn tất")]
    public void Booking_next_steps_follow_authenticated_status(string status, string expected)
    {
        var fact = new AssistantToolResult("bookings.detail", JsonSerializer.SerializeToElement(new { id = 71, bookingCode = "B71", status }));
        var answer = AssistantBookingStatus.Render(fact, "vi")!;
        Assert.Contains(expected, answer.Content);
        Assert.Equal("OpenBooking", answer.Actions.Single().Type);
        Assert.Equal("71", answer.Actions.Single().ResourceId);
    }

    [Theory]
    [InlineData("Pending")]
    [InlineData("Approved")]
    [InlineData("DepositPaid")]
    [InlineData("InProgress")]
    [InlineData("Completed")]
    public void Authenticated_booking_guidance_survives_the_final_guard_in_both_languages(string status)
    {
        var fact = new AssistantToolResult("bookings.detail", JsonSerializer.SerializeToElement(new { id = 71, bookingCode = "B71", status }));
        foreach (var locale in new[] { "vi", "en" })
        {
            var answer = AssistantBookingStatus.Render(fact, locale)!;
            Assert.Equal(answer.Content, AssistantBusinessNarrativeGuard.Apply(answer).Content);
        }
    }
    private sealed class TestLogger : ILogger<AssistantProcessor>
    {
        public string? Warning;
        public IDisposable? BeginScope<TState>(TState state) where TState : notnull => null;
        public bool IsEnabled(LogLevel level) => true;
        public void Log<TState>(LogLevel level, EventId id, TState state, Exception? error, Func<TState, Exception?, string> formatter)
        { if (level >= LogLevel.Warning) Warning = formatter(state, error); }
    }
    private sealed class BookingClient(string text) : IAssistantAiClient, IAssistantTools
    {
        public int Plans { get; private set; }
        public Task<AssistantPlan> PlanAsync(IReadOnlyList<AssistantHistoryItem> history, CancellationToken ct)
        {
            Plans++;
            return Task.FromResult(new AssistantPlan(text, [new("vehicles.detail", JsonSerializer.SerializeToElement(new { id = 24 }))]) {
                Intent = "BOOKING_REQUEST", RentalUpdate = Patch(text, ("pickupDate", "2090-12-06"), ("returnDate", "2090-12-07"), ("pickupTime", "08:00"), ("returnTime", "08:00")) });
        }
        public Task<AssistantCompletion> CompleteAsync(AssistantGenerationRequest request, CancellationToken ct) => throw new InvalidOperationException("No extra completion is necessary for a booking review");
        public Task<AssistantToolResult> ExecuteAsync(long userId, AssistantToolCall call, CancellationToken ct) => Task.FromResult(Detail());
    }
}
