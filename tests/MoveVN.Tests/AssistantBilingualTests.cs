using System.Net;
using System.Text.Json;
using System.Text.Json.Nodes;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Diagnostics;
using MoveVN.Domain.Entities;
using MoveVN.Infrastructure.Persistence;
using Microsoft.Extensions.Configuration;
using MoveVN.Application.Common.Exceptions;
using MoveVN.Application.Modules.Assistant;
using MoveVN.Infrastructure.Services.Assistant;

namespace MoveVN.Tests;

public sealed class AssistantBilingualTests
{
    [Theory]
    [InlineData("Please answer in English", "vi", "vi", "en")]
    [InlineData("Trả lời bằng tiếng Việt", "en", "en", "vi")]
    [InlineData("I need a seven-seater in Đà Nẵng", "vi", "vi", "en")]
    [InlineData("Tìm xe 7 chỗ cho tôi", "en", "en", "vi")]
    [InlineData("Tôi cần dịch giấy tờ sang tiếng Anh không?", "vi", "en", "vi")]
    [InlineData("Kia Morning", "vi", "en", "vi")]
    [InlineData("Is it available?", "vi", "vi", "en")]
    [InlineData("Can I pay?", "vi", "vi", "en")]
    [InlineData("700k", "en", "vi", "en")]
    [InlineData("OK", null, "en", "en")]
    [InlineData("OK", null, null, "vi")]
    [InlineData("I'd like something comfortable with room for luggage", "vi", "vi", "en")]
    [InlineData("Something spacious and quieter for the family", "vi", "vi", "en")]
    [InlineData("Xe comfortable hơn nhưng vẫn giữ số tự động nhé", "en", "en", "vi")]
    public void Reply_language_has_deterministic_precedence(string text, string? previous, string? ui, string expected) =>
        Assert.Equal(expected, AssistantLanguage.Resolve(text, previous, ui));

    [Fact]
    public void English_turn_localizes_the_fast_social_response_without_a_provider()
    {
        using var turn = new AssistantTurnExecution(Guid.NewGuid(), Guid.NewGuid(), 1, Guid.NewGuid(), 1, DateTime.UtcNow, DateTime.UtcNow.AddSeconds(60), 0, null, 0) { ReplyLocale = "en" };
        Assert.StartsWith("Hello!", AssistantInputPolicy.SmallTalk("hello")!.Content);
        Assert.Equal("en", AssistantInputPolicy.SmallTalk("thanks")!.ReplyLocale);
    }

    [Theory]
    [InlineData("Hello, how can you help?", "en")]
    [InlineData("What can you help me with?", "en")]
    [InlineData("Bạn có thể giúp gì cho mình?", "vi")]
    public void Pure_capability_questions_need_no_model_round_trip(string content, string locale)
    {
        using var turn = new AssistantTurnExecution(Guid.NewGuid(), Guid.NewGuid(), 1, Guid.NewGuid(), 1,
            DateTime.UtcNow, DateTime.UtcNow.AddSeconds(60), 0, null, 0) { ReplyLocale = locale };
        var answer = AssistantInputPolicy.SmallTalk(content);
        Assert.NotNull(answer);
        Assert.Equal("small_talk", answer.Outcome);
        Assert.Equal(locale, answer.ReplyLocale);
    }

    [Theory]
    [InlineData("Hello, find me a car in Da Nang")]
    [InlineData("How can you help me cancel my booking?")]
    [InlineData("Bạn có thể giúp tìm xe 7 chỗ không?")]
    public void Greetings_cannot_swallow_a_real_rental_request(string content) =>
        Assert.Null(AssistantInputPolicy.SmallTalk(content));

    [Fact]
    public async Task Queued_turn_freezes_locale_and_replay_checks_ui_context()
    {
        await using var fixture = await AssistantTestFixture.CreateAsync();
        var service = fixture.Service();
        var conversation = await service.CreateAsync(1, default);
        var id = Guid.NewGuid();
        var request = new SendAssistantMessageRequest(id, "hello") { UiLocale = "vi" };
        var sent = await service.SendAsync(conversation.Id, 1, request, default);
        Assert.Equal(sent.Id, (await service.SendAsync(conversation.Id, 1, request, default)).Id);
        await Assert.ThrowsAsync<AppException>(() => service.SendAsync(conversation.Id, 1, request with { UiLocale = "en" }, default));
        await Assert.ThrowsAsync<AppException>(() => service.SendAsync(conversation.Id, 1, request with { Context = new(99) }, default));
        await fixture.Processor().ProcessMessageAsync(sent.Id, default);
        var result = await service.GetMessageAsync(conversation.Id, sent.Id, 1, default);
        Assert.Equal("en", result.Answer!.ReplyLocale);
        Assert.StartsWith("Hello!", result.Answer.Content);
        Assert.Contains("Find a rental car", result.Answer.QuickReplies);
        var stored = await fixture.Session().SingleAsync<MoveVN.Domain.Entities.AssistantMessage>(message => message.Id == sent.Id, default);
        Assert.Equal("en", stored.ReplyLocale);
        Assert.Equal("vi", stored.UiLocale);
        var trace = await fixture.Session().SingleAsync<MoveVN.Domain.Entities.AssistantTrace>(item => item.MessageId == sent.Id && item.Tool == "turn.completed", default);
        Assert.Equal("en", trace.ReplyLocale);
        Assert.Equal("small_talk", trace.Outcome);
        Assert.DoesNotContain("hello", trace.ResultSummary, StringComparison.OrdinalIgnoreCase);
        var usage = JsonSerializer.Deserialize<JsonElement>(fixture.Db.AssistantOperationReceipts.Single(item => item.OperationId == sent.Id).ResultJson!);
        Assert.Equal("en", usage.GetProperty("replyLocale").GetString());
    }

    [Fact]
    public async Task A_later_language_change_cannot_rewrite_an_earlier_queued_reply()
    {
        await using var fixture = await AssistantTestFixture.CreateAsync();
        var service = fixture.Service();
        var conversation = await service.CreateAsync(1, default);
        var english = await service.SendAsync(conversation.Id, 1, new(Guid.NewGuid(), "hello"), default);
        var vietnamese = await service.SendAsync(conversation.Id, 1, new(Guid.NewGuid(), "xin chào"), default);
        await fixture.Processor().ProcessMessageAsync(english.Id, default);
        await fixture.Processor().ProcessMessageAsync(vietnamese.Id, default);
        Assert.StartsWith("Hello!", (await service.GetMessageAsync(conversation.Id, english.Id, 1, default)).Answer!.Content);
        Assert.StartsWith("Chào bạn!", (await service.GetMessageAsync(conversation.Id, vietnamese.Id, 1, default)).Answer!.Content);
    }

    [Theory]
    [InlineData("budget 50 USD per day")]
    [InlineData("budget 50 EUR per day")]
    [InlineData("budget £50 per day")]
    [InlineData("budget 50 dollars per day")]
    public void Foreign_currency_proposals_preserve_existing_vnd_budget(string text)
    {
        var state = new ConversationState { ActiveFilters = new() { ["dailyPriceTo"] = 700000 } };
        AssistantStateReducer.Apply(state, new() { ["dailyPriceTo"] = 50 }, text);
        Assert.Equal(700000, state.ActiveFilters["dailyPriceTo"]!.GetValue<int>());
        Assert.True(AssistantLanguage.HasForeignCurrency(text));
    }

    [Fact]
    public void A_time_reply_uses_only_the_single_pending_clock_question()
    {
        var state = new ConversationState { ReplyLocale = "en", ActiveFilters = new() { ["startAt"] = "2027-11-14T08:00:00+07:00" } };
        state.Memory.PendingQuestion = "What pickup time would you prefer?";
        AssistantStateReducer.Apply(state, new() { ["startAt"] = "2027-11-14T15:00:00+07:00" }, "at 3 pm");
        Assert.Equal("Confirmed", state.SlotEvidence["startAt"].Confirmation);
        state.Memory.PendingQuestion = "What pickup and return times would you prefer?";
        AssistantStateReducer.Apply(state, new() { ["startAt"] = "2027-11-14T16:00:00+07:00" }, "at 4 pm");
        Assert.Equal("2027-11-14T15:00:00+07:00", state.ActiveFilters["startAt"]!.GetValue<string>());
    }

    [Theory]
    [InlineData("Extend the rental by one day")]
    [InlineData("one more day please")]
    [InlineData("Thuê thêm 1 ngày")]
    public void Natural_extension_phrases_preserve_start_and_remain_unconfirmed(string text)
    {
        var state = new ConversationState { ActiveFilters = new() { ["startAt"] = "2027-11-14T15:00:00+07:00", ["endAt"] = "2027-11-16T11:00:00+07:00" } };
        AssistantStateReducer.Apply(state, new() { ["endAt"] = "2027-11-17T11:00:00+07:00" }, text);
        Assert.Equal("2027-11-14T15:00:00+07:00", state.ActiveFilters["startAt"]!.GetValue<string>());
        Assert.Equal("2027-11-17T11:00:00+07:00", state.ActiveFilters["endAt"]!.GetValue<string>());
        Assert.Equal("inferred", state.SlotEvidence["endAt"].Origin);
        Assert.Equal("Unconfirmed", state.SlotEvidence["endAt"].Confirmation);
    }

    [Fact]
    public void Relative_dates_are_applied_once_per_user_message_across_nlu_and_agent_passes()
    {
        var state = new ConversationState { ActiveFilters = new() { ["startAt"] = "2027-11-06T08:00:00+07:00", ["endAt"] = "2027-11-08T08:00:00+07:00" } };
        var first = Guid.NewGuid();
        AssistantStateReducer.Apply(state, new() { ["endAt"] = "2027-11-09T08:00:00+07:00" }, "Extend the rental by one day", first, 1);
        AssistantStateReducer.Apply(state, new() { ["endAt"] = "2027-11-10T08:00:00+07:00", ["seatsMin"] = 7 }, "Extend the rental by one day, 7 seats", first, 1);
        Assert.Equal("2027-11-09T08:00:00+07:00", state.ActiveFilters["endAt"]!.GetValue<string>());
        Assert.Equal(7, state.ActiveFilters["seatsMin"]!.GetValue<int>());
        AssistantStateReducer.Apply(state, new() { ["endAt"] = "2027-11-10T08:00:00+07:00" }, "one more day", Guid.NewGuid(), 2);
        Assert.Equal("2027-11-10T08:00:00+07:00", state.ActiveFilters["endAt"]!.GetValue<string>());
    }

    [Theory]
    [InlineData("seven-seater, automatic, under 700,000 VND per day in Hanoi", "Ha Noi")]
    [InlineData("7 seats, automatic, 700k per day in HCMC", "Ho Chi Minh")]
    public void English_input_normalizes_literal_constraints_without_losing_state(string input, string province)
    {
        var state = new ConversationState { ReplyLocale = "en", ActiveFilters = new() { ["startAt"] = "2027-11-14T08:00:00+07:00" } };
        AssistantStateReducer.Apply(state, new() { ["seatsMin"] = 7, ["transmission"] = "Automatic", ["dailyPriceTo"] = 700000, ["province"] = province }, input);
        Assert.Equal(7, state.ActiveFilters["seatsMin"]!.GetValue<int>());
        Assert.Equal("Automatic", state.ActiveFilters["transmission"]!.GetValue<string>());
        Assert.Equal(700000, state.ActiveFilters["dailyPriceTo"]!.GetValue<int>());
        Assert.Equal(province, state.ActiveFilters["province"]!.GetValue<string>());
        Assert.Equal("2027-11-14T08:00:00+07:00", state.ActiveFilters["startAt"]!.GetValue<string>());
    }

    [Theory]
    [InlineData("I do not want automatic")]
    [InlineData("not an automatic car")]
    [InlineData("no automatic please")]
    public void English_negation_cannot_authorize_a_positive_filter(string text)
    {
        var state = new ConversationState();
        AssistantStateReducer.Apply(state, new() { ["transmission"] = "Automatic" }, text);
        Assert.Null(state.ActiveFilters["transmission"]);
        Assert.NotNull(state.InferredCandidates["transmission"]);
    }

    [Theory]
    [InlineData("Pickup at 10 am", "Manual")]
    [InlineData("Please use automatic transmission", "Automatic")]
    [InlineData("Hộp số AT nhé", "Automatic")]
    [InlineData("Transmission AT please", "Automatic")]
    public void English_clock_preposition_is_not_evidence_of_automatic_transmission(string content, string expected)
    {
        var state = new ConversationState { ActiveFilters = new() { ["transmission"] = "Manual" } };
        AssistantStateReducer.Apply(state, new() { ["transmission"] = "Automatic" }, content);
        Assert.Equal(expected, state.ActiveFilters["transmission"]!.GetValue<string>());
    }

    [Theory]
    [InlineData("not automatic")]
    [InlineData("I do not want automatic")]
    [InlineData("Không muốn xe số tự động nữa")]
    public void Rejecting_the_active_transmission_clears_only_that_constraint_and_waits_for_a_choice(string text)
    {
        var state = new ConversationState { ReplyLocale = "en", ActiveFilters = new() { ["transmission"] = "Automatic", ["dailyPriceTo"] = 700000, ["startAt"] = "2027-11-14T08:00:00+07:00" } };
        AssistantConversationObligations.Observe(state, text, Guid.NewGuid(), 1, DateTime.UtcNow);
        Assert.Null(state.ActiveFilters["transmission"]);
        Assert.Equal(700000, state.ActiveFilters["dailyPriceTo"]!.GetValue<int>());
        Assert.Equal("2027-11-14T08:00:00+07:00", state.ActiveFilters["startAt"]!.GetValue<string>());
        Assert.Contains(state.Memory.BlockedFields, field => field.Field == "transmission" && field.Reason == "preference");
        Assert.Contains("transmission", state.Memory.PendingQuestion);
        AssistantConversationObligations.Observe(state, "Manual please", Guid.NewGuid(), 2, DateTime.UtcNow);
        Assert.Equal("Manual", state.ActiveFilters["transmission"]!.GetValue<string>());
        Assert.DoesNotContain(state.Memory.BlockedFields, field => field.Field == "transmission");
    }

    [Fact]
    public async Task A_rejected_active_transmission_cannot_be_shown_as_an_exact_match()
    {
        await using var fixture = await AssistantTestFixture.CreateAsync();
        var session = fixture.Session();
        var store = new ConversationContextStore(fixture.Db, session);
        var conversation = await fixture.Service().CreateAsync(1, default);
        var state = await store.LoadAsync(conversation.Id, 1, default);
        state.ActiveFilters["transmission"] = "Automatic";
        await store.SaveAsync(conversation.Id, 1, state, default);
        var provider = new StatefulPipelineClient();
        var message = await fixture.Service().SendAsync(conversation.Id, 1, new(Guid.NewGuid(), "not automatic"), default);
        await new AssistantProcessor(fixture.Db, session, provider, fixture.Provider, provider, fixture.Notifications,
            Microsoft.Extensions.Logging.Abstractions.NullLogger<AssistantProcessor>.Instance, contextStore: store).ProcessMessageAsync(message.Id, default);
        var answer = (await fixture.Service().GetMessageAsync(conversation.Id, message.Id, 1, default)).Answer!;
        Assert.Empty(answer.Cards);
        Assert.Equal("CLARIFY_PREFERENCE", answer.ReasonCode);
        Assert.Equal(1, answer.Content.Count(character => character == '?'));
        Assert.Contains("transmission", answer.Content);
    }

    [Fact]
    public async Task Transmission_clarification_does_not_discard_an_independent_explicit_return_date()
    {
        await using var fixture = await AssistantTestFixture.CreateAsync();
        var session = fixture.Session();
        var store = new ConversationContextStore(fixture.Db, session);
        var conversation = await fixture.Service().CreateAsync(1, default);
        var state = await store.LoadAsync(conversation.Id, 1, default);
        state.ActiveFilters = new() { ["transmission"] = "Automatic", ["seatsMin"] = 7, ["dailyPriceTo"] = 700000,
            ["startAt"] = "2030-12-05T10:00:00+07:00", ["endAt"] = "2030-12-08T10:00:00+07:00" };
        await store.SaveAsync(conversation.Id, 1, state, default);
        var provider = new StatefulPipelineClient { FirstSearchArguments = JsonSerializer.SerializeToElement(new { transmission = "Automatic", endDate = "2030-12-09T10:00:00+07:00" }) };
        var message = await fixture.Service().SendAsync(conversation.Id, 1,
            new(Guid.NewGuid(), "not automatic; change return to 2030-12-09 at 10 am"), default);
        await new AssistantProcessor(fixture.Db, session, provider, fixture.Provider, provider, fixture.Notifications,
            Microsoft.Extensions.Logging.Abstractions.NullLogger<AssistantProcessor>.Instance, contextStore: store).ProcessMessageAsync(message.Id, default);
        var latest = await store.LoadAsync(conversation.Id, 1, default);
        Assert.Null(latest.ActiveFilters["transmission"]);
        Assert.Equal("2030-12-09T10:00:00+07:00", latest.ActiveFilters["endAt"]!.GetValue<string>());
        Assert.Equal(message.Id, latest.SlotEvidence["endAt"].SourceMessageId);
        Assert.Equal("2030-12-05T10:00:00+07:00", latest.ActiveFilters["startAt"]!.GetValue<string>());
        Assert.Equal(700000, latest.ActiveFilters["dailyPriceTo"]!.GetValue<int>());
        Assert.Contains(latest.Memory.BlockedFields, field => field.Field == "transmission");
        Assert.Equal(0, provider.Searches);
    }

    [Fact]
    public void English_dates_times_and_ambiguous_values_preserve_confirmation_guards()
    {
        var state = new ConversationState { ReplyLocale = "en" };
        AssistantStateReducer.Apply(state, new() { ["startAt"] = "2027-11-14T15:00:00+07:00", ["endAt"] = "2027-11-16T11:00:00+07:00" }, "Pickup November 14, 2027 at 3 pm; return November 16, 2027 at 11 am");
        Assert.Equal("Confirmed", state.SlotEvidence["startAt"].Confirmation);
        Assert.Equal("Confirmed", state.SlotEvidence["endAt"].Confirmation);
        var old = state.ActiveFilters.ToJsonString();
        AssistantStateReducer.Apply(state, new() { ["startAt"] = "2027-03-04T08:00:00+07:00", ["dailyPriceTo"] = 50 }, "pickup 03/04, $50 per day");
        Assert.Equal(old, state.ActiveFilters.ToJsonString());
        var browsing = new ConversationState { ReplyLocale = "en" };
        AssistantStateReducer.Apply(browsing, new() { ["startAt"] = "2026-11-14T08:00:00+07:00", ["endAt"] = "2026-11-15T08:00:00+07:00" }, "this weekend", acceptedAt: new(2026, 11, 11, 0, 0, 0, DateTimeKind.Utc));
        Assert.Null(browsing.ActiveFilters["startAt"]);
        Assert.NotNull(browsing.InferredCandidates["startAt"]);
    }

    [Theory]
    [InlineData("Nhận xe 03/04", "vi")]
    [InlineData("Pickup 03/04", "en")]
    public void Ambiguous_numeric_dates_require_confirmation_in_both_languages(string text, string locale)
    {
        var state = new ConversationState { ReplyLocale = locale };
        AssistantConversationObligations.Observe(state, text, Guid.NewGuid(), 1, DateTime.UtcNow);
        Assert.Contains(state.Memory.BlockedFields, field => field.Field == "dates" && field.Reason == "date");
        AssistantStateReducer.Apply(state, new() { ["startAt"] = "2027-04-03T08:00:00+07:00" }, text);
        Assert.Null(state.ActiveFilters["startAt"]);
        var answer = AssistantConversationObligations.Complete(new("", [], [], []) { RentalPeriod = new("2027-04-03", null) }, state, locale);
        Assert.Null(answer.RentalPeriod);
        Assert.Equal(1, answer.Content.Count(character => character == '?'));
    }

    [Fact]
    public void Named_vehicle_and_followup_references_use_only_shown_ids()
    {
        var state = new ConversationState { FocusVehicleId = 1, ShownVehicles = [new(1, 1, 700000, "Toyota Vios"), new(2, 2, 900000, "Kia Carnival")] };
        AssistantStateReducer.Apply(state, new() { ["focusVehicleId"] = 2 }, "The Kia Carnival please");
        Assert.Equal(2, state.FocusVehicleId);
        AssistantStateReducer.Apply(state, new() { ["focusVehicleId"] = 2 }, "that car");
        Assert.Equal(2, state.FocusVehicleId);
        AssistantStateReducer.Apply(state, new() { ["focusVehicleId"] = 99 }, "the second car");
        Assert.Equal(2, state.FocusVehicleId);
    }

    [Fact]
    public void Windows_keep_latest_turn_and_complete_pairs()
    {
        var history = Enumerable.Range(1, 20).SelectMany(index => new[] { new AssistantHistoryItem("user", "q" + index), new AssistantHistoryItem("assistant", "a" + index) }).Append(new("user", "latest")).ToArray();
        foreach (var limit in new[] { 21, 7 })
        {
            var compact = AssistantHistoryWindow.Compact(history, limit);
            Assert.Equal(limit, compact.Count);
            Assert.Equal("user", compact[0].Role);
            Assert.Equal("latest", compact[^1].Content);
        }
    }

    [Fact]
    public void English_guard_fallback_retains_cards_and_never_confirms_payment()
    {
        var card = new AssistantToolResult("vehicles.search", JsonSerializer.SerializeToElement(new { items = new[] { new { id = 1 } } }));
        var guarded = AssistantBusinessNarrativeGuard.Apply(new("Payment confirmed.", [], [card], []));
        var localized = AssistantOutputLocalization.Apply(guarded, "en");
        Assert.Contains("has not confirmed", localized.Content);
        Assert.Same(guarded.Cards, localized.Cards);
        Assert.Equal("partial", localized.Outcome);
        Assert.True(AssistantEvidenceGuard.NeedsVerification("Foreign passport and international driving permit eligibility"));
        Assert.Equal("UNGROUNDED_OUTPUT", GroundingRenderer.RepairFeedback("Price {{unknown}} 100", new Dictionary<string, string>()).ReasonCode);
    }

    [Fact]
    public async Task Source_supported_policy_numbers_require_verification_and_never_authorize_business_prices()
    {
        var source = new AssistantSource(1, 1, "Policy", "policy", "Minimum age is 21. The administrative fee is 700000 VND.");
        const string content = "Minimum age is 21. The rental price is 700000 VND.";
        var denied = GroundingRenderer.Render(content, new Dictionary<string, string>());
        Assert.True(denied.Rejected);
        var factory = new CaptureFactory(_ => Task.FromResult(new HttpResponseMessage(HttpStatusCode.OK) { Content = new StringContent("{\"supported\":true,\"reasonCode\":\"SUPPORTED\"}") }));
        var config = new ConfigurationBuilder().AddInMemoryCollection(new Dictionary<string, string?> { ["Assistant:BaseUrl"] = "https://ai.test.invalid", ["Assistant:ApiKey"] = "test-only" }).Build();
        var verified = await AssistantEvidenceGuard.VerifyAsync(null, new HttpAssistantClient(factory, config), "Minimum age is 21.", [source], default);
        Assert.True(verified);
        var allowed = AssistantPolicySentences.NumericSentences(content, [source]);
        Assert.Contains("Minimum age is 21.", allowed);
        Assert.DoesNotContain("The rental price is 700000 VND.", allowed);
        var rendered = GroundingRenderer.Render(content, new Dictionary<string, string>(), verified ? allowed : null);
        Assert.Contains("21", rendered.Content);
        Assert.DoesNotContain("700000", rendered.Content);
        Assert.True(rendered.Rejected);
        Assert.Contains("Drivers must reside in Vietnam.", AssistantPolicySentences.Extract("Drivers must reside in Vietnam.", true));
        Assert.Contains("There is no additional charge.", AssistantPolicySentences.Extract("There is no additional charge.", true));
    }

    [Fact]
    public void English_search_outage_is_not_reported_as_an_empty_catalog()
    {
        var source = new AssistantSource(1, 1, "Policy", "policy", "Current policy.");
        var lookup = new AssistantToolResult("vehicles.search", JsonSerializer.SerializeToElement(new { lookupStatus = "unavailable" }));
        var answer = AssistantBusinessNarrativeGuard.Apply(new("No cars are available.", [source], [lookup], []));
        var localized = AssistantOutputLocalization.Apply(answer, "en");
        Assert.Equal("partial", localized.Outcome);
        Assert.Contains("cannot confirm whether cars are available", localized.Content);
        Assert.Same(answer.Sources, localized.Sources);
    }

    [Fact]
    public async Task Pipeline_retains_verified_constraints_and_named_references_across_social_turns()
    {
        await using var fixture = await AssistantTestFixture.CreateAsync();
        // Selecting a shown vehicle now validates its live catalog identity.
        await using var catalog = new AppDbContext(new DbContextOptionsBuilder<AppDbContext>().UseInMemoryDatabase(Guid.NewGuid().ToString())
            .ConfigureWarnings(warnings => warnings.Ignore(InMemoryEventId.TransactionIgnoredWarning)).Options);
        catalog.Users.Add(new() { Id = 1, Email = "selection@test.invalid", FullName = "Test", Status = "Active" });
        catalog.VehicleBrand.Add(new() { Id = 1, Name = "Toyota", VehicleType = "Car" });
        foreach (var id in Enumerable.Range(1, 8))
        {
            catalog.VehicleModel.Add(new() { Id = id, BrandId = 1, Name = "Car" + id });
            catalog.Vehicles.Add(new() { Id = id, BrandId = 1, ModelId = id, OwnerId = 1, VehicleType = "Car", Status = "Approved", PricePerDay = 500000 });
        }
        await catalog.SaveChangesAsync();
        var session = fixture.Session(catalog);
        var store = new ConversationContextStore(catalog, session);
        var ai = new StatefulPipelineClient();
        var processor = new AssistantProcessor(catalog, session, ai, fixture.Provider, ai, fixture.Notifications,
            Microsoft.Extensions.Logging.Abstractions.NullLogger<AssistantProcessor>.Instance, contextStore: store);
        var conversation = await fixture.Service(catalog).CreateAsync(1, default);
        async Task Send(string text)
        {
            var message = await fixture.Service(catalog).SendAsync(conversation.Id, 1, new(Guid.NewGuid(), text), default);
            await processor.ProcessMessageAsync(message.Id, default);
            Assert.Equal("Completed", (await fixture.Service(catalog).GetMessageAsync(conversation.Id, message.Id, 1, default)).Status);
        }
        await Send("Tìm xe 7 chỗ từ 14/11/2027 đến 16/11/2027, ngân sách 700k mỗi ngày");
        for (var index = 0; index < 14; index++) await Send("hello");
        await Send("5 chỗ thôi, giữ ngày và ngân sách");
        var state = await store.LoadAsync(conversation.Id, 1, default);
        Assert.Equal(5, state.ActiveFilters["seatsMin"]!.GetValue<int>());
        Assert.Equal(700000, state.ActiveFilters["dailyPriceTo"]!.GetValue<int>());
        Assert.Equal("2027-11-14T08:00:00+07:00", state.ActiveFilters["startAt"]!.GetValue<string>());
        Assert.Equal("2027-11-16T08:00:00+07:00", state.ActiveFilters["endAt"]!.GetValue<string>());
        Assert.Equal("5", ai.LastSearch.GetProperty("seatCount").GetString());
        Assert.Equal(700000, ai.LastSearch.GetProperty("dailyPriceTo").GetInt32());
        Assert.Equal(8, state.ShownVehicles.Count);
        Assert.Equal("Toyota Car7", state.ShownVehicles[6].Name);
        Assert.Equal("vehicles.search", state.Memory.Topic);
        await Send("The seventh car please");
        state = await store.LoadAsync(conversation.Id, 1, default);
        Assert.Equal(7, state.FocusVehicleId);
        Assert.Equal(3, ai.Plans);
    }

    [Theory]
    [InlineData("AI_TOOLS_UNSUPPORTED", "Completed", 1)]
    [InlineData("AI_PROVIDER_ERROR", "Failed", 0)]
    public async Task Only_an_initial_tool_capability_preflight_can_use_the_read_only_pipeline(string code, string expectedStatus, int expectedPlans)
    {
        await using var fixture = await AssistantTestFixture.CreateAsync();
        var ai = new StatefulPipelineClient();
        var config = new ConfigurationBuilder().AddInMemoryCollection(new Dictionary<string, string?> { ["Assistant:Mode"] = "agent" }).Build();
        var processor = new AssistantProcessor(fixture.Db, fixture.Session(), ai, fixture.Provider, ai, fixture.Notifications,
            Microsoft.Extensions.Logging.Abstractions.NullLogger<AssistantProcessor>.Instance, config, new RejectingAgent(code));
        var conversation = await fixture.Service().CreateAsync(1, default);
        var sent = await fixture.Service().SendAsync(conversation.Id, 1, new(Guid.NewGuid(), "Find a car with 7 seats"), default);
        await processor.ProcessMessageAsync(sent.Id, default);
        var result = await fixture.Service().GetMessageAsync(conversation.Id, sent.Id, 1, default);
        Assert.Equal(expectedStatus, result.Status);
        Assert.Equal(expectedPlans, ai.Plans);
        Assert.Empty(fixture.Db.SupportTickets);
        if (result.Answer != null) Assert.Empty(result.Answer.Actions.Where(action => action.Type.Contains("Confirm", StringComparison.OrdinalIgnoreCase)));
    }

    [Theory]
    [InlineData("Mazda3 is available.")]
    [InlineData("The Mazda3 is in stock.")]
    [InlineData("Mazda3 is free on those dates.")]
    [InlineData("Xe Mazda3 còn trống.")]
    [InlineData("I cannot verify payment, but Mazda3 is available.")]
    public void Availability_claims_require_a_positive_checked_live_result(string content)
    {
        var card = new AssistantToolResult("vehicles.search", JsonSerializer.SerializeToElement(new { availabilityChecked = false, lookupStatus = "success", items = new[] { new { id = 1, brandName = "Mazda", modelName = "3" } } }));
        var result = AssistantOutputLocalization.Apply(AssistantBusinessNarrativeGuard.Apply(new(content, [], [card], [])), "en");
        Assert.Equal("AVAILABILITY_UNVERIFIED", result.ReasonCode);
        Assert.Equal("partial", result.Outcome);
        Assert.Contains("has not been verified", result.Content);
        var checkedCard = card with { Data = JsonSerializer.SerializeToElement(new { availabilityChecked = true, lookupStatus = "success", items = new[] { new { id = 1 } } }) };
        Assert.Equal(content, AssistantBusinessNarrativeGuard.Apply(new(content, [], [checkedCard], [])).Content);
    }

    [Fact]
    public void Passive_booking_confirmation_cannot_be_inferred_from_a_pending_record()
    {
        var record = new AssistantToolResult("bookings.detail", JsonSerializer.SerializeToElement(new { id = 1, status = "Pending" }));
        var result = AssistantBusinessNarrativeGuard.Apply(new("Your booking is confirmed for Mazda3.", [], [record], []));
        Assert.Equal("BOOKING_UNCONFIRMED", result.ReasonCode);
    }

    [Theory]
    [InlineData("Your rental has been extended to December 10.", true)]
    [InlineData("The booking has been updated.", true)]
    [InlineData("The search dates have been updated.", false)]
    public void Search_date_edits_do_not_prove_an_existing_booking_was_extended(string content, bool rejected)
    {
        var result = AssistantBusinessNarrativeGuard.Apply(new(content, [], [], []));
        Assert.Equal(rejected, result.ReasonCode == "BOOKING_CHANGE_UNCONFIRMED");
    }

    [Theory]
    [InlineData("The rental price is 900k VND per day.", true)]
    [InlineData("Your budget is 900k VND per day and the price is 900k VND per day.", true)]
    [InlineData("The rental price is 700,000 VND per day.", false)]
    [InlineData("Ngân sách của bạn là 900k mỗi ngày.", false)]
    [InlineData("Giá thuê là 700.000 ₫ mỗi ngày.", false)]
    public void A_budget_is_not_price_evidence(string content, bool rejected)
    {
        var card = new AssistantToolResult("vehicles.search", JsonSerializer.SerializeToElement(new { items = new[] { new { id = 1, pricePerDay = 700000 } }, appliedFilters = new { dailyPriceTo = 900000 } }));
        var result = AssistantBusinessNarrativeGuard.Apply(new(content, [], [card], []));
        Assert.Equal(rejected, result.ReasonCode == "PRICE_UNVERIFIED");
    }

    [Fact]
    public void A_trip_minimum_budget_is_not_converted_to_a_maximum_budget()
    {
        var state = new ConversationState();
        AssistantConversationObligations.Observe(state, "budget at least 700k for the whole trip", Guid.NewGuid(), 1, DateTime.UtcNow);
        Assert.Equal(700000, state.ActiveFilters["priceFrom"]!.GetValue<decimal>());
        Assert.Null(state.ActiveFilters["priceTo"]);
        Assert.Null(state.ActiveFilters["dailyPriceTo"]);
    }

    [Fact]
    public async Task A_daily_minimum_cannot_be_sent_as_a_trip_floor_to_the_catalog()
    {
        await using var fixture = await AssistantTestFixture.CreateAsync();
        var session = fixture.Session();
        var store = new ConversationContextStore(fixture.Db, session);
        var conversation = await fixture.Service().CreateAsync(1, default);
        var provider = new StatefulPipelineClient { FirstSearchArguments = JsonSerializer.SerializeToElement(new { priceFrom = 700000 }) };
        var message = await fixture.Service().SendAsync(conversation.Id, 1, new(Guid.NewGuid(), "budget at least 700k per day for 3 days"), default);
        await new AssistantProcessor(fixture.Db, session, provider, fixture.Provider, provider, fixture.Notifications,
            Microsoft.Extensions.Logging.Abstractions.NullLogger<AssistantProcessor>.Instance, contextStore: store).ProcessMessageAsync(message.Id, default);
        var state = await store.LoadAsync(conversation.Id, 1, default);
        Assert.Null(state.ActiveFilters["priceFrom"]);
        Assert.Equal(0, provider.Searches); // A 300k/day, 900k/trip car must not appear as satisfying a 700k/day floor.
        var answer = (await fixture.Service().GetMessageAsync(conversation.Id, message.Id, 1, default)).Answer!;
        Assert.Empty(answer.Cards);
        Assert.Equal("CLARIFY_DAILY_MINIMUM", answer.ReasonCode);
        Assert.Equal(1, answer.Content.Count(character => character == '?'));
        AssistantConversationObligations.Observe(state, "At least 700k for the whole trip", Guid.NewGuid(), 2, DateTime.UtcNow);
        Assert.Equal(700000, state.ActiveFilters["priceFrom"]!.GetValue<decimal>());
        Assert.DoesNotContain(state.Memory.BlockedFields, field => field.Reason == "daily_minimum");
    }

    [Fact]
    public void A_mixed_ambiguous_pickup_and_explicit_return_cannot_authorize_a_guessed_pickup()
    {
        var state = new ConversationState { ReplyLocale = "vi", ActiveFilters = new() { ["startAt"] = "2027-04-01T08:00:00+07:00", ["endAt"] = "2027-04-06T10:00:00+07:00" } };
        var messageId = Guid.NewGuid();
        const string content = "Nhận xe 03/04 lúc 8h; trả xe 2027-04-05 lúc 10h";
        AssistantConversationObligations.Observe(state, content, messageId, 1, DateTime.UtcNow);
        AssistantStateReducer.Apply(state, new() { ["startAt"] = "2027-04-05T08:00:00+07:00", ["endAt"] = "2027-04-05T10:00:00+07:00" }, content, messageId, 1);
        AssistantConversationObligations.ResolveEvidencedFields(state, messageId);
        Assert.Equal("2027-04-01T08:00:00+07:00", state.ActiveFilters["startAt"]!.GetValue<string>());
        Assert.Contains(state.Memory.BlockedFields, field => field.Field == "dates");
        Assert.Null(AssistantConversationObligations.SearchFilters(state)["startAt"]);
    }

    [Theory]
    [InlineData("I need a car from 2030-12-06 to 2030-12-08, budget under 700k per day")]
    [InlineData("I need a car from Hanoi, budget under 700k per day")]
    [InlineData("Thuê từ 2030-12-06 đến 2030-12-08, ngân sách dưới 700k mỗi ngày")]
    public void Date_and_location_prepositions_cannot_turn_a_budget_ceiling_into_a_floor(string content)
    {
        var state = new ConversationState();
        AssistantConversationObligations.Observe(state, content, Guid.NewGuid(), 1, DateTime.UtcNow);
        Assert.Null(state.ActiveFilters["priceFrom"]);
        Assert.Equal(700000, state.ActiveFilters["dailyPriceTo"]!.GetValue<decimal>());
        AssistantStateReducer.Apply(state, new() { ["priceFrom"] = 700000 }, content);
        Assert.Null(state.ActiveFilters["priceFrom"]);
    }

    [Fact]
    public void English_measured_specifications_still_require_current_catalog_evidence()
    {
        var fact = new AssistantToolResult("vehicles.detail", JsonSerializer.SerializeToElement(new { id = 1, seatCount = 5 }));
        Assert.True(AssistantSpecificationGuard.Unsupported("This is a 7-seater car.", [fact]));
        Assert.False(AssistantSpecificationGuard.Unsupported("This car has 5 seats.", [fact]));
    }

    [Fact]
    public void An_unrelated_verified_policy_cannot_resolve_a_foreign_document_question()
    {
        var state = new ConversationState();
        state.Memory.UnresolvedTopics.Add(new("foreign_documents", "US", Guid.NewGuid()));
        var result = AssistantConversationObligations.Complete(new("The deposit is defined in your quote.", [new(1, 1, "Deposit", "deposit", "The deposit is defined in your quote.")], [], []) { PolicyVerified = true }, state, "en");
        Assert.Single(state.Memory.UnresolvedTopics);
        Assert.Contains("foreign driving-document", result.Content);
    }

    [Theory]
    [InlineData("{\"car_name\":\"Mazda3\",\"brand\":\"Mazda\",\"model\":\"3\"}", "Mazda3")]
    [InlineData("{\"model\":\"3\",\"brand\":\"Mazda\",\"car_name\":\"Mazda3\"}", "Mazda3")]
    [InlineData("{\"model\":\"3\",\"brand\":\"Mazda\"}", "Mazda 3")]
    public async Task Full_vehicle_names_are_not_overwritten_by_auxiliary_nlu_fields(string updates, string expected)
    {
        var factory = new CaptureFactory(_ => Task.FromResult(new HttpResponseMessage(HttpStatusCode.OK) { Content = new StringContent("{\"intent\":\"SEARCH_CARS\",\"context_updates\":" + updates + "}") }));
        var config = new ConfigurationBuilder().AddInMemoryCollection(new Dictionary<string, string?> { ["Assistant:BaseUrl"] = "https://ai.test.invalid", ["Assistant:ApiKey"] = "test-only" }).Build();
        var state = await new AssistantNluClient(factory, config).UnderstandAsync(new(), [new("user", "Do you have a Mazda3?")], default);
        Assert.Equal(expected, state.ActiveFilters["keyword"]!.GetValue<string>());
    }

    private sealed class RejectingAgent(string code) : IAgentOrchestrator
    {
        public Task<AssistantAnswer> RunAsync(Guid conversationId, Guid messageId, long userId, IReadOnlyList<AssistantHistoryItem> history, CancellationToken ct) => throw new AssistantProviderException(code);
    }

    [Fact]
    public async Task Composite_requests_keep_policy_and_clear_constraints_while_asking_one_blocked_field_at_a_time()
    {
        await using var fixture = await AssistantTestFixture.CreateAsync();
        var provider = new CompositeClient();
        fixture.Db.CmsPages.Single().Content = CompositeClient.Policy;
        await fixture.Db.SaveChangesAsync();
        var session = fixture.Session();
        var store = new ConversationContextStore(fixture.Db, session);
        var processor = new AssistantProcessor(fixture.Db, session, provider, provider, provider, fixture.Notifications,
            Microsoft.Extensions.Logging.Abstractions.NullLogger<AssistantProcessor>.Instance, contextStore: store);
        var conversation = await fixture.Service().CreateAsync(1, default);
        var initial = await store.LoadAsync(conversation.Id, 1, default);
        initial.ActiveFilters["dailyPriceTo"] = 600000;
        await store.SaveAsync(conversation.Id, 1, initial, default);
        var first = await fixture.Service().SendAsync(conversation.Id, 1, new(Guid.NewGuid(), "Can I rent an automatic seven-seat car in Hanoi with a US driving licence this weekend, under $50/day?"), default);
        await processor.ProcessMessageAsync(first.Id, default);
        var answer = (await fixture.Service().GetMessageAsync(conversation.Id, first.Id, 1, default)).Answer!;
        Assert.Contains(CompositeClient.Policy, answer.Content);
        Assert.Contains("budget in VND", answer.Content);
        Assert.Equal(1, answer.Content.Count(character => character == '?'));
        Assert.False(provider.FirstSearch.TryGetProperty("dailyPriceTo", out _));
        Assert.False(provider.FirstSearch.TryGetProperty("startDate", out _));
        var afterFirst = await store.LoadAsync(conversation.Id, 1, default);
        Assert.Equal(600000, afterFirst.ActiveFilters["dailyPriceTo"]!.GetValue<int>());
        Assert.Null(afterFirst.ActiveFilters["startAt"]);
        Assert.Contains(afterFirst.Memory.BlockedFields, field => field.Reason == "currency" && field.SourceMessageId == first.Id);
        Assert.Contains(afterFirst.Memory.UnresolvedTopics, topic => topic.Key == "foreign_documents" && topic.CountryHint == "US" && topic.SourceMessageId == first.Id);
        var second = await fixture.Service().SendAsync(conversation.Id, 1, new(Guid.NewGuid(), "900,000 VND per day"), default);
        await processor.ProcessMessageAsync(second.Id, default);
        var afterSecond = await store.LoadAsync(conversation.Id, 1, default);
        Assert.Equal(900000, afterSecond.ActiveFilters["dailyPriceTo"]!.GetValue<decimal>());
        Assert.Equal(7, afterSecond.ActiveFilters["seatsMin"]!.GetValue<int>());
        Assert.Equal("Automatic", afterSecond.ActiveFilters["transmission"]!.GetValue<string>());
        Assert.Equal("Ha Noi", afterSecond.ActiveFilters["province"]!.GetValue<string>());
        Assert.DoesNotContain(afterSecond.Memory.BlockedFields, field => field.Reason == "currency");
        Assert.Contains(afterSecond.Memory.BlockedFields, field => field.Field == "dates");
        Assert.Contains(afterSecond.Memory.UnresolvedTopics, topic => topic.Key == "foreign_documents");
        var secondAnswer = (await fixture.Service().GetMessageAsync(conversation.Id, second.Id, 1, default)).Answer!;
        Assert.Contains("pickup and return dates", secondAnswer.Content);
        Assert.Equal(1, secondAnswer.Content.Count(character => character == '?'));
        Assert.Equal(2, provider.Retrievals);
        Assert.Empty(fixture.Db.SupportTickets);
        Assert.Empty(await fixture.Documents.ReadAsync<MoveVN.Domain.Entities.AssistantBookingDraft>(_ => true, default));
    }

    [Theory]
    [InlineData("Khách nước ngoài có thể dùng hộ chiếu, bằng lái nước sở tại và IDP.")]
    [InlineData("Bạn được hủy miễn phí trong 24 giờ và hoàn tiền đầy đủ.")]
    public async Task Default_pipeline_never_delivers_a_policy_claim_rejected_by_verification(string unsafeContent)
    {
        await using var fixture = await AssistantTestFixture.CreateAsync();
        var provider = new PolicyOnlyClient(unsafeContent);
        fixture.Db.CmsPages.Single().Content = PolicyOnlyClient.Policy;
        await fixture.Db.SaveChangesAsync();
        var conversation = await fixture.Service().CreateAsync(1, default);
        var message = await fixture.Service().SendAsync(conversation.Id, 1, new(Guid.NewGuid(), "Cho tôi biết chính sách MoveVN"), default);
        await new AssistantProcessor(fixture.Db, fixture.Session(), provider, provider, fixture.Provider, fixture.Notifications,
            Microsoft.Extensions.Logging.Abstractions.NullLogger<AssistantProcessor>.Instance).ProcessMessageAsync(message.Id, default);
        var answer = (await fixture.Service().GetMessageAsync(conversation.Id, message.Id, 1, default)).Answer!;
        Assert.Equal("POLICY_UNVERIFIED", answer.ReasonCode);
        Assert.DoesNotContain(unsafeContent, answer.Content);
        Assert.Contains(answer.Actions, action => action.Type == "RequestHandoff");
        Assert.Equal(1, provider.Verifications);
    }

    private sealed class CompositeClient : IAssistantAiClient, IAssistantTools, IAssistantRetrievalClient, IAssistantEvidenceVerifier
    {
        public const string Policy = "Foreign driving licence eligibility must be checked by staff.";
        private int plans;
        public int Retrievals { get; private set; }
        public JsonElement FirstSearch { get; private set; }
        public Task<AssistantPlan> PlanAsync(IReadOnlyList<AssistantHistoryItem> history, CancellationToken ct)
        {
            plans++;
            return Task.FromResult(new AssistantPlan("cars", plans == 1 ? [new("vehicles.search", JsonSerializer.SerializeToElement(new { seatCount = "7", transmission = "Automatic", province = "Ha Noi", dailyPriceTo = 50, startDate = "2027-11-14T08:00:00+07:00", endDate = "2027-11-15T08:00:00+07:00" }))] : []));
        }
        public Task<AssistantCompletion> CompleteAsync(AssistantGenerationRequest request, CancellationToken ct) => Task.FromResult(new AssistantCompletion(Policy, [new(1, 1)], true));
        public Task<AssistantVerification> VerifyAsync(string content, IReadOnlyList<AssistantSource> sources, CancellationToken ct) => Task.FromResult(new AssistantVerification(true, "SUPPORTED"));
        public Task<IReadOnlyList<AssistantRetrievalHit>> RetrieveAsync(string query, CancellationToken ct) { Retrievals++; Assert.Contains("foreign", query); return Task.FromResult<IReadOnlyList<AssistantRetrievalHit>>([new(1, 1, Policy)]); }
        public Task<AssistantToolResult> ExecuteAsync(long userId, AssistantToolCall call, CancellationToken ct)
        {
            FirstSearch = call.Arguments;
            return Task.FromResult(new AssistantToolResult(call.Name, JsonSerializer.SerializeToElement(new { lookupStatus = "success", availabilityChecked = false, items = new[] { new { id = 1, pricePerDay = 700000, seatCount = 7 } } })));
        }
    }
    private sealed class PolicyOnlyClient(string content) : IAssistantAiClient, IAssistantRetrievalClient, IAssistantEvidenceVerifier
    {
        public const string Policy = "A valid driving licence and identity review are required. Foreign documents require staff confirmation. Cancellation terms depend on the booking.";
        public int Verifications { get; private set; }
        public Task<AssistantPlan> PlanAsync(IReadOnlyList<AssistantHistoryItem> history, CancellationToken ct) => Task.FromResult(new AssistantPlan("policy", []));
        public Task<AssistantCompletion> CompleteAsync(AssistantGenerationRequest request, CancellationToken ct) => Task.FromResult(new AssistantCompletion(content, [new(1, 1)], false));
        public Task<IReadOnlyList<AssistantRetrievalHit>> RetrieveAsync(string query, CancellationToken ct) => Task.FromResult<IReadOnlyList<AssistantRetrievalHit>>([new(1, 1, Policy)]);
        public Task<AssistantVerification> VerifyAsync(string text, IReadOnlyList<AssistantSource> sources, CancellationToken ct) { Verifications++; return Task.FromResult(new AssistantVerification(false, "UNSUPPORTED")); }
    }

    private sealed class StatefulPipelineClient : IAssistantAiClient, IAssistantTools
    {
        public int Plans { get; private set; }
        public int Searches { get; private set; }
        public JsonElement? FirstSearchArguments { get; init; }
        public JsonElement LastSearch { get; private set; }
        public Task<AssistantPlan> PlanAsync(IReadOnlyList<AssistantHistoryItem> history, CancellationToken ct)
        {
            Plans++;
            var arguments = Plans == 1 ? FirstSearchArguments ?? JsonSerializer.SerializeToElement(new { seatCount = "7", dailyPriceTo = 700000, startDate = "2027-11-14T08:00:00+07:00", endDate = "2027-11-16T08:00:00+07:00" })
                : Plans == 2 ? JsonSerializer.SerializeToElement(new { seatCount = "5" }) : JsonSerializer.SerializeToElement(new { id = 7 });
            return Task.FromResult(new AssistantPlan("xe", [new(Plans < 3 ? "vehicles.search" : "vehicles.detail", arguments)]));
        }
        public Task<AssistantCompletion> CompleteAsync(AssistantGenerationRequest request, CancellationToken ct) => Task.FromResult(new AssistantCompletion("Here are the verified car details.", [], false));
        public Task<AssistantToolResult> ExecuteAsync(long userId, AssistantToolCall call, CancellationToken ct)
        {
            if (call.Name == "vehicles.search")
            {
                Searches++;
                LastSearch = call.Arguments;
                return Task.FromResult(new AssistantToolResult(call.Name, JsonSerializer.SerializeToElement(new { lookupStatus = "success", availabilityChecked = true,
                    items = Enumerable.Range(1, 8).Select(id => new { id, brandName = "Toyota", modelName = "Car" + id, pricePerDay = 500000 }) })));
            }
            return Task.FromResult(new AssistantToolResult(call.Name, JsonSerializer.SerializeToElement(new { id = 7, brandName = "Toyota", modelName = "Car7", pricePerDay = 500000 })));
        }
    }

    [Fact]
    public async Task Real_clients_emit_python_contract_fixture()
    {
        var payloads = new Dictionary<string, JsonElement>();
        var factory = new CaptureFactory(async request => {
            var route = request.RequestUri!.AbsolutePath.Split('/').Last();
            payloads[route] = JsonSerializer.Deserialize<JsonElement>(await request.Content!.ReadAsStringAsync());
            var result = route switch {
                "plan" => "{\"query\":\"rental policy\",\"tools\":[]}",
                "complete" => "{\"content\":\"Please check the policy.\",\"sources\":[],\"suggestHandoff\":false}",
                "step" => "{\"type\":\"final\",\"content\":\"Please check the policy.\",\"calls\":[],\"sources\":[]}",
                "verify" => "{\"supported\":true,\"reasonCode\":\"SUPPORTED\"}",
                "understand" => "{\"intent\":\"SEARCH_CAR\",\"context_updates\":{}}", _ => "[]" };
            return new(HttpStatusCode.OK) { Content = new StringContent(result) };
        });
        var configuration = new ConfigurationBuilder().AddInMemoryCollection(new Dictionary<string, string?> { ["Assistant:BaseUrl"] = "https://ai.test.invalid", ["Assistant:ApiKey"] = "test-only" }).Build();
        using var turn = new AssistantTurnExecution(Guid.NewGuid(), Guid.NewGuid(), 1, Guid.NewGuid(), 1, DateTime.UtcNow, DateTime.UtcNow.AddSeconds(60), 0, null, 0) { ReplyLocale = "en" };
        var history = Enumerable.Range(0, 20).SelectMany(index => new[] {
            new AssistantHistoryItem("user", "Find a car") { MessageId = Guid.NewGuid(), ReceivedAt = DateTime.UtcNow },
            new AssistantHistoryItem("assistant", "Here are cars") { References = JsonSerializer.SerializeToElement(new[] { new { id = 1 } }), RentalPeriod = new("2027-11-14", "2027-11-16") } }).Append(new("user", "What documents do I need?")).ToArray();
        var source = new AssistantSource(1, 2, "Rental policy", "rental-policy", "Read the policy.") { PolicyKey = "rental", PolicyScope = "customer", EffectiveFromUtc = DateTime.UtcNow, EffectiveToUtc = null, SupersedesPageId = 3, ContentHash = "fixture-hash", ChunkId = "1:0", RetrievedAt = DateTime.UtcNow };
        var document = new AssistantPolicyDocument(1, 2, source.Title, source.Excerpt) { PolicyKey = source.PolicyKey, PolicyScope = source.PolicyScope, EffectiveFromUtc = source.EffectiveFromUtc, SupersedesPageId = source.SupersedesPageId, ContentHash = source.ContentHash, ChunkId = source.ChunkId };
        var client = new HttpAssistantClient(factory, configuration);
        turn.StateContext = new ConversationState { ReplyLocale = "en" };
        await client.PlanAsync(history, default);
        await client.CompleteAsync(new(history, [source], []), default);
        await client.StepAsync(new(DateTimeOffset.UtcNow.ToString("O"), "Customer", turn.StateContext, history, [], [], 1, true, []) { ReplyLocale = "en", RepairFeedback = new("UNGROUNDED_OUTPUT", ["missing"], "Use supplied facts.") }, default);
        await client.RetrieveAsync("documents giay to", [document], default);
        await client.VerifyAsync("Read the policy.", [source], default);
        await new AssistantNluClient(factory, configuration).UnderstandAsync(new(), history, default);
        Assert.Equal(21, payloads["plan"].GetProperty("history").GetArrayLength());
        Assert.Equal(21, payloads["complete"].GetProperty("history").GetArrayLength());
        Assert.Equal(21, payloads["understand"].GetProperty("history").GetArrayLength());
        Assert.Equal(7, payloads["step"].GetProperty("messages").GetArrayLength());
        Assert.Equal("en", payloads["verify"].GetProperty("replyLocale").GetString());
        Assert.Equal("en", payloads["retrieve"].GetProperty("replyLocale").GetString());
        Assert.Equal("en", payloads["complete"].GetProperty("state").GetProperty("replyLocale").GetString());
        var root = new DirectoryInfo(AppContext.BaseDirectory);
        while (root != null && !File.Exists(Path.Combine(root.FullName, "MoveVN.sln"))) root = root.Parent;
        // Isolated build artifacts may live outside the checkout.
        if (root == null)
        {
            root = new DirectoryInfo(Directory.GetCurrentDirectory());
            while (root != null && !File.Exists(Path.Combine(root.FullName, "MoveVN.sln"))) root = root.Parent;
        }
        if (root == null)
        {
            root = new DirectoryInfo(Path.GetDirectoryName(SourcePath())!);
            while (root != null && !File.Exists(Path.Combine(root.FullName, "MoveVN.sln"))) root = root.Parent;
        }
        Assert.NotNull(root);
        var directory = Path.Combine(root.FullName, "artifacts");
        Directory.CreateDirectory(directory);
        await File.WriteAllTextAsync(Path.Combine(directory, "assistant-wire-contract.json"), JsonSerializer.Serialize(payloads, new JsonSerializerOptions { WriteIndented = true }));
    }

    private sealed class CaptureFactory(Func<HttpRequestMessage, Task<HttpResponseMessage>> respond) : IHttpClientFactory
    {
        public HttpClient CreateClient(string name) => new(new CaptureHandler(respond));
    }
    private static string SourcePath([System.Runtime.CompilerServices.CallerFilePath] string source = "") => source;
    private sealed class CaptureHandler(Func<HttpRequestMessage, Task<HttpResponseMessage>> respond) : HttpMessageHandler
    {
        protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken) => respond(request);
    }
}
