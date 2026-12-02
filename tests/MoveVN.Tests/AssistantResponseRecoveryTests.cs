using System.Text.Json;
using FluentAssertions;
using Microsoft.Extensions.Logging.Abstractions;
using MoveVN.Application.Modules.Assistant;
using MoveVN.Infrastructure.Services.Assistant;

namespace MoveVN.Tests;

public sealed class AssistantResponseRecoveryTests
{
    [Theory]
    [InlineData("Tìm xe 7 chỗ", "7 chỗ")]
    [InlineData("Find a car with 7 seats", "7 seats")]
    public async Task Fast_catalog_response_mentions_applied_filters_in_the_customers_language(string messageText, string expected)
    {
        await using var f = await AssistantTestFixture.CreateAsync();
        var conversation = await f.Service().CreateAsync(1, default);
        var message = await f.Service().SendAsync(conversation.Id, 1, new(Guid.NewGuid(), messageText), default);
        var provider = new SearchWithBrokenCompletion("AI_TIMEOUT", appliedFilters: JsonSerializer.SerializeToElement(new { seatCount = "7" }));
        await new AssistantProcessor(f.Db, f.Session(), provider, f.Provider, provider, f.Notifications,
            NullLogger<AssistantProcessor>.Instance).ProcessMessageAsync(message.Id, default);
        var result = await f.Service().GetMessageAsync(conversation.Id, message.Id, 1, default);
        result.Status.Should().Be("Completed");
        result.Answer!.Content.Should().Contain(expected).And.NotContain("còn trống").And.NotContain("are available");
        provider.CompletionCalls.Should().Be(0);
    }

    [Fact]
    public async Task Invalid_search_filters_ask_for_clarification_instead_of_claiming_no_cars()
    {
        await using var f = await AssistantTestFixture.CreateAsync();
        var conversation = await f.Service().CreateAsync(1, default);
        var message = await f.Service().SendAsync(conversation.Id, 1, new(Guid.NewGuid(), "lọc xe giúp tôi"), default);
        var provider = new InvalidFilterProvider();
        await new AssistantProcessor(f.Db, f.Session(), provider, f.Provider, provider, f.Notifications,
            NullLogger<AssistantProcessor>.Instance).ProcessMessageAsync(message.Id, default);
        var result = await f.Service().GetMessageAsync(conversation.Id, message.Id, 1, default);
        result.Status.Should().Be("Completed");
        result.Answer!.Outcome.Should().Be("clarification");
        result.Answer.Content.Should().Contain("hộp số").And.NotContain("không có xe");
        result.Answer.Cards.Should().BeEmpty();
    }

    private sealed class InvalidFilterProvider : IAssistantAiClient, IAssistantTools
    {
        public Task<AssistantPlan> PlanAsync(IReadOnlyList<AssistantHistoryItem> history, CancellationToken ct) =>
            Task.FromResult(new AssistantPlan("car", [new("vehicles.search", JsonSerializer.SerializeToElement(new { type = "Car" }))]));
        public Task<AssistantToolResult> ExecuteAsync(long userId, AssistantToolCall call, CancellationToken ct) =>
            throw new MoveVN.Application.Common.Exceptions.ValidationException(["Bạn muốn hộp số nào?"]);
        public Task<AssistantCompletion> CompleteAsync(AssistantGenerationRequest request, CancellationToken ct) =>
            throw new InvalidOperationException("A validation error must not go through answer generation.");
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task Vector_ranking_fallback_keeps_catalog_evidence_and_does_not_invent_availability(bool empty)
    {
        await using var f = await AssistantTestFixture.CreateAsync();
        var conversation = await f.Service().CreateAsync(1, default);
        var message = await f.Service().SendAsync(conversation.Id, 1, new(Guid.NewGuid(), "Gợi ý xe 7 chỗ"), default);
        var provider = new SearchWithBrokenCompletion("AI_TIMEOUT", empty: empty,
            fallbackReason: "No AI candidates matched the public vehicle filters.");
        await new AssistantProcessor(f.Db, f.Session(), provider, f.Provider, provider, f.Notifications,
            NullLogger<AssistantProcessor>.Instance).ProcessMessageAsync(message.Id, default);

        var result = await f.Service().GetMessageAsync(conversation.Id, message.Id, 1, default);
        result.Status.Should().Be("Completed");
        provider.CompletionCalls.Should().Be(0);
        result.Answer!.Cards.Should().ContainSingle();
        if (empty) result.Answer.Content.Should().Contain("lịch trống chưa được kiểm tra");
        else result.Answer.Content.Should().Contain("Mình tìm được xe");
        result.Answer.Content.Should().NotContain("thời gian hiện tại").And.NotContain("ngày khác");
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task A_catalog_outage_is_not_an_empty_search_even_when_generation_fails(bool withPolicy)
    {
        await using var f = await AssistantTestFixture.CreateAsync();
        var conversation = await f.Service().CreateAsync(1, default);
        var message = await f.Service().SendAsync(conversation.Id, 1, new(Guid.NewGuid(), "Tìm xe 7 chỗ ngày mai"), default);
        var provider = new SearchWithBrokenCompletion("AI_TIMEOUT", empty: true, policy: withPolicy, unavailable: true);
        await new AssistantProcessor(f.Db, f.Session(), provider, f.Provider, provider, f.Notifications,
            NullLogger<AssistantProcessor>.Instance).ProcessMessageAsync(message.Id, default);
        var result = await f.Service().GetMessageAsync(conversation.Id, message.Id, 1, default);
        result.Status.Should().Be("Completed");
        result.Answer!.Content.Should().NotContain("chưa tìm thấy").And.NotContain("mở rộng khu vực").And.NotContain("không có xe");
        result.Answer.Outcome.Should().Be("partial");
        if (!withPolicy) { provider.CompletionCalls.Should().Be(0); result.Answer.Content.Should().Contain("gián đoạn"); }
    }
    [Theory]
    [InlineData("8", true)]
    [InlineData("999999", false)]
    public async Task Clarifying_a_customer_day_does_not_need_policy_retrieval_or_invented_numbers(string day, bool valid)
    {
        await using var f = await AssistantTestFixture.CreateAsync();
        var conversation = await f.Service().CreateAsync(1, default);
        var message = await f.Service().SendAsync(conversation.Id, 1, new(Guid.NewGuid(), "đổi sang ngày 8 đi"), default);
        var provider = new ClarifyingProvider(day);
        await new AssistantProcessor(f.Db, f.Session(), provider, provider, f.Provider, f.Notifications,
            NullLogger<AssistantProcessor>.Instance).ProcessMessageAsync(message.Id, default);
        var result = await f.Service().GetMessageAsync(conversation.Id, message.Id, 1, default);
        result.Status.Should().Be("Completed");
        if (valid) result.Answer!.Content.Should().Contain("ngày 8");
        else { result.Answer!.Content.Should().NotContain(day); result.Answer.Outcome.Should().Be("insufficient_evidence"); }
        provider.RetrievalCalls.Should().Be(0);
    }

    private sealed class ClarifyingProvider(string day) : IAssistantAiClient, IAssistantRetrievalClient
    {
        public int RetrievalCalls;
        public Task<AssistantPlan> PlanAsync(IReadOnlyList<AssistantHistoryItem> history, CancellationToken ct) =>
            Task.FromResult(new AssistantPlan("", []) { Intent = "CLARIFICATION" });
        public Task<AssistantCompletion> CompleteAsync(AssistantGenerationRequest request, CancellationToken ct) =>
            Task.FromResult(new AssistantCompletion($"Bạn muốn đổi ngày nhận hay ngày trả sang ngày {day}?", [], false));
        public Task<IReadOnlyList<AssistantRetrievalHit>> RetrieveAsync(string query, CancellationToken ct) { RetrievalCalls++; throw new InvalidOperationException("No policy lookup needed for a calendar clarification"); }
    }

    [Fact]
    public async Task Long_conversation_keeps_original_customer_request_and_typed_server_references()
    {
        await using var f = await AssistantTestFixture.CreateAsync();
        var conversation = await f.Service().CreateAsync(1, default);
        const string original = "Xe 7 chỗ số tự động, 2 triệu mỗi ngày ở Đà Nẵng";
        var provider = new SearchWithBrokenCompletion("AI_TIMEOUT");
        var processor = new AssistantProcessor(f.Db, f.Session(), provider, f.Provider, provider, f.Notifications, NullLogger<AssistantProcessor>.Instance);
        var first = await f.Service().SendAsync(conversation.Id, 1, new(Guid.NewGuid(), original), default);
        await processor.ProcessMessageAsync(first.Id, default);
        for (var index = 0; index < 14; index++)
        {
            var social = await f.Service().SendAsync(conversation.Id, 1, new(Guid.NewGuid(), "hello"), default);
            await processor.ProcessMessageAsync(social.Id, default);
        }
        var latest = await f.Service().SendAsync(conversation.Id, 1, new(Guid.NewGuid(), "thôi 5 chỗ cũng được, giữ ngày và ngân sách"), default);
        await processor.ProcessMessageAsync(latest.Id, default);
        provider.LastHistory!.Should().Contain(x => x.Role == "user" && x.Content == original && x.MessageId == first.Id && x.ReceivedAt != null);
        provider.LastHistory.Should().Contain(x => x.Role == "assistant" && x.References != null);
        provider.LastHistory!.Last().Content.Should().Contain("5 chỗ");
    }
    [Fact]
    public async Task Selected_car_after_budget_search_keeps_car_and_dates_and_asks_only_for_clocks()
    {
        await using var f = await AssistantTestFixture.CreateAsync();
        var conversation = await f.Service().CreateAsync(1, default);
        var first = await f.Service().SendAsync(conversation.Id, 1, new(Guid.NewGuid(), "tôi có 4 triệu muốn thuê xe trong 2 ngày thì có xe gì"), default);
        var browse = new SearchWithBrokenCompletion("AI_TIMEOUT");
        await new AssistantProcessor(f.Db, f.Session(), browse, f.Provider, browse, f.Notifications,
            NullLogger<AssistantProcessor>.Instance).ProcessMessageAsync(first.Id, default);
        var next = await f.Service().SendAsync(conversation.Id, 1, new(Guid.NewGuid(), "tôi muốn đặt vf9 ngày 2026-11-04 đến 2026-11-06"), default);
        var provider = new SelectedCar();
        await new AssistantProcessor(f.Db, f.Session(), provider, f.Provider, provider, f.Notifications,
            NullLogger<AssistantProcessor>.Instance).ProcessMessageAsync(next.Id, default);
        var result = await f.Service().GetMessageAsync(conversation.Id, next.Id, 1, default);
        result.Status.Should().Be("Completed");
        result.Answer!.Content.Should().Contain("lúc mấy giờ").And.NotContain("chưa tìm thấy").And.NotContain("đặt xe thành công");
        result.Answer.RentalPeriod.Should().Be(new AssistantRentalPeriod("2026-11-04", "2026-11-06"));
        result.Answer.Cards.Single().Data.GetProperty("id").GetInt32().Should().Be(3);
        provider.CompletionCalls.Should().Be(0);
    }

    private sealed class SelectedCar : IAssistantAiClient, IAssistantTools
    {
        public int CompletionCalls;
        public Task<AssistantPlan> PlanAsync(IReadOnlyList<AssistantHistoryItem> history, CancellationToken ct) => Task.FromResult(
            new AssistantPlan("VF 9", [new("vehicles.detail", JsonSerializer.SerializeToElement(new { id = 3 }))]) {
                Intent = "CREATE_BOOKING", RentalPeriod = JsonSerializer.SerializeToElement(new { startAt = "2026-11-04", endAt = "2026-11-06", startEvidence = "2026-11-04", endEvidence = "2026-11-06" }) });
        public Task<AssistantToolResult> ExecuteAsync(long user, AssistantToolCall call, CancellationToken ct) => Task.FromResult(
            new AssistantToolResult(call.Name, JsonSerializer.SerializeToElement(new { id = 3, brandName = "VinFast", modelName = "VF 9", pricePerDay = 2310000 })));
        public Task<AssistantCompletion> CompleteAsync(AssistantGenerationRequest request, CancellationToken ct) { CompletionCalls++; throw new AssistantProviderException("AI_TIMEOUT"); }
    }

    [Fact]
    public async Task Informational_followups_without_new_dates_keep_the_original_form_day()
    {
        await using var f = await AssistantTestFixture.CreateAsync();
        var conversation = await f.Service().CreateAsync(1, default);
        foreach (var text in new[] { "Tìm xe 7 chỗ ngày mai", "Xe này có công nghệ gì", "Xe này là xe điện hả", "Sạc đầy đi bao xa" })
        {
            var request = await f.Service().SendAsync(conversation.Id, 1, new(Guid.NewGuid(), text), default);
            var provider = new SearchWithBrokenCompletion("AI_TIMEOUT", period: text.Contains("ngày mai")
                ? JsonSerializer.SerializeToElement(new { startAt = "2026-11-04", startEvidence = "ngày mai" }) : null);
            await new AssistantProcessor(f.Db, f.Session(), provider, f.Provider, provider, f.Notifications,
                NullLogger<AssistantProcessor>.Instance).ProcessMessageAsync(request.Id, default);
            var result = await f.Service().GetMessageAsync(conversation.Id, request.Id, 1, default);
            result.Answer!.RentalPeriod!.StartAt.Should().Be("2026-11-04");
            result.Answer.RentalPeriod.EndAt.Should().BeNull();
        }
    }
    [Fact]
    public async Task A_budget_followup_retains_the_previously_resolved_day_as_unconfirmed_context()
    {
        await using var f = await AssistantTestFixture.CreateAsync();
        var conversation = await f.Service().CreateAsync(1, default);
        var first = await f.Service().SendAsync(conversation.Id, 1, new(Guid.NewGuid(), "Xe 7 chỗ ngày mai, 1 triệu mỗi ngày"), default);
        var initial = new SearchWithBrokenCompletion("AI_TIMEOUT", period: JsonSerializer.SerializeToElement(new {
            startAt = "2026-10-29", startEvidence = "ngày mai" }));
        var failureLog = new ProcessingFailureLog();
        await new AssistantProcessor(f.Db, f.Session(), initial, f.Provider, initial, f.Notifications,
            failureLog).ProcessMessageAsync(first.Id, default);
        var firstResult = await f.Service().GetMessageAsync(conversation.Id, first.Id, 1, default);
        firstResult.Status.Should().Be("Completed", "the original lookup must finish before testing history retention; error={0}; exception={1}",
            firstResult.ErrorCode, failureLog.Failure?.ToString());
        var next = await f.Service().SendAsync(conversation.Id, 1, new(Guid.NewGuid(), "2 triệu thì sao"), default);
        var followup = new FailFirstPlan();
        await new AssistantProcessor(f.Db, f.Session(), followup, f.Provider, f.Provider, f.Notifications,
            NullLogger<AssistantProcessor>.Instance).ProcessMessageAsync(next.Id, default);
        followup.LastHistory!.Should().Contain(x => x.Role == "assistant" && x.Content.Contains("Unconfirmed rental form dates:") && x.Content.Contains("2026-10-29"));
    }
    [Fact]
    public async Task Simple_catalog_search_renders_verified_cards_without_a_second_model_call()
    {
        await using var f = await AssistantTestFixture.CreateAsync();
        var provider = new SearchWithBrokenCompletion("AI_INVALID_RESPONSE");
        var conversation = await f.Service().CreateAsync(1, default);
        var message = await f.Service().SendAsync(conversation.Id, 1, new(Guid.NewGuid(), "Tìm xe 7 chỗ ngày mai, 2 triệu mỗi ngày"), default);
        await new AssistantProcessor(f.Db, f.Session(), provider, f.Provider, provider, f.Notifications,
            NullLogger<AssistantProcessor>.Instance).ProcessMessageAsync(message.Id, default);
        var result = await f.Service().GetMessageAsync(conversation.Id, message.Id, 1, default);
        result.Status.Should().Be("Completed");
        provider.CompletionCalls.Should().Be(0);
        result.Answer!.Cards.Should().ContainSingle();
        result.Answer.Content.Should().Contain("Đặt xe nhanh").And.NotContain("2026").And.NotContain("900000");
    }
    [Theory]
    [InlineData("ngày mai", "2026-10-29", true)]
    [InlineData("chỉ có trong lời AI", "2026-10-29", false)]
    [InlineData("ngày mai", "not-a-date", false)]
    public async Task Form_prefill_keeps_a_known_day_but_never_promotes_unbacked_model_values(string proof, string date, bool accepted)
    {
        await using var f = await AssistantTestFixture.CreateAsync();
        var conversation = await f.Service().CreateAsync(1, default);
        var message = await f.Service().SendAsync(conversation.Id, 1, new(Guid.NewGuid(), "Tìm xe 7 chỗ ngày mai"), default);
        var provider = new SearchWithBrokenCompletion("AI_TIMEOUT", period: JsonSerializer.SerializeToElement(new {
            startAt = date, startEvidence = proof, endAt = (string?)null }));
        await new AssistantProcessor(f.Db, f.Session(), provider, f.Provider, provider, f.Notifications,
            NullLogger<AssistantProcessor>.Instance).ProcessMessageAsync(message.Id, default);
        var result = await f.Service().GetMessageAsync(conversation.Id, message.Id, 1, default);
        result.Status.Should().Be("Completed");
        if (accepted) { result.Answer!.RentalPeriod!.StartAt.Should().Be(date); result.Answer.RentalPeriod.EndAt.Should().BeNull(); }
        else result.Answer!.RentalPeriod.Should().BeNull();
    }
    [Fact]
    public async Task A_failed_response_does_not_remove_the_customers_requirements_from_the_next_turn()
    {
        await using var f = await AssistantTestFixture.CreateAsync();
        var conversation = await f.Service().CreateAsync(1, default);
        const string original = "Tìm xe 7 chỗ ngày mai, ngân sách 1 triệu mỗi ngày";
        var first = await f.Service().SendAsync(conversation.Id, 1, new(Guid.NewGuid(), original), default);
        var provider = new FailFirstPlan();
        var processor = new AssistantProcessor(f.Db, f.Session(), provider, f.Provider, f.Provider, f.Notifications,
            NullLogger<AssistantProcessor>.Instance);
        await processor.ProcessMessageAsync(first.Id, default);
        (await f.Service().GetMessageAsync(conversation.Id, first.Id, 1, default)).Status.Should().Be("Failed");
        var next = await f.Service().SendAsync(conversation.Id, 1, new(Guid.NewGuid(), "2 triệu thì sao"), default);
        await processor.ProcessMessageAsync(next.Id, default);
        provider.LastHistory!.Where(x => x.Role == "user").Select(x => x.Content)
            .Should().ContainInOrder(original, "2 triệu thì sao");
    }

    private sealed class FailFirstPlan : IAssistantAiClient
    {
        public IReadOnlyList<AssistantHistoryItem>? LastHistory { get; private set; }
        public Task<AssistantPlan> PlanAsync(IReadOnlyList<AssistantHistoryItem> history, CancellationToken ct)
        {
            LastHistory = history.ToArray();
            throw new AssistantProviderException("AI_TIMEOUT");
        }
        public Task<AssistantCompletion> CompleteAsync(AssistantGenerationRequest request, CancellationToken ct) =>
            throw new InvalidOperationException("No response can be generated without a plan.");
    }
    private sealed class ProcessingFailureLog : Microsoft.Extensions.Logging.ILogger<AssistantProcessor>
    {
        public Exception? Failure { get; private set; }
        public IDisposable? BeginScope<TState>(TState state) where TState : notnull => null;
        public bool IsEnabled(Microsoft.Extensions.Logging.LogLevel level) => true;
        public void Log<TState>(Microsoft.Extensions.Logging.LogLevel level, Microsoft.Extensions.Logging.EventId eventId,
            TState state, Exception? exception, Func<TState, Exception?, string> formatter)
        { if (exception != null) Failure = exception; }
    }
    [Fact]
    public async Task Empty_catalog_without_dates_does_not_call_generation_or_claim_no_availability_tomorrow()
    {
        await using var f = await AssistantTestFixture.CreateAsync();
        var provider = new SearchWithBrokenCompletion("AI_TIMEOUT", empty: true);
        var conversation = await f.Service().CreateAsync(1, default);
        var message = await f.Service().SendAsync(conversation.Id, 1, new(Guid.NewGuid(), "Tìm xe 7 chỗ ngày mai, ngân sách 1 triệu mỗi ngày"), default);
        await new AssistantProcessor(f.Db, f.Session(), provider, f.Provider, provider, f.Notifications,
            NullLogger<AssistantProcessor>.Instance).ProcessMessageAsync(message.Id, default);
        var result = await f.Service().GetMessageAsync(conversation.Id, message.Id, 1, default);
        result.Status.Should().Be("Completed");
        result.Answer!.Content.Should().Contain("lịch trống chưa được kiểm tra").And.NotContain("ngày mai");
        provider.CompletionCalls.Should().Be(0);
    }
    [Theory]
    [InlineData("AI_TIMEOUT")]
    [InlineData("AI_RATE_LIMITED")]
    [InlineData("AI_PROVIDER_ERROR")]
    [InlineData("AI_INVALID_RESPONSE")]
    [InlineData("AI_REQUEST_REJECTED")]
    [InlineData("AI_INPUT_TOO_LARGE")]
    public async Task Verified_search_results_survive_a_generation_outage(string code)
    {
        await using var f = await AssistantTestFixture.CreateAsync();
        var provider = new SearchWithBrokenCompletion(code, policy: true);
        var conversation = await f.Service().CreateAsync(1, default);
        var message = await f.Service().SendAsync(conversation.Id, 1, new(Guid.NewGuid(), "Tìm xe 7 chỗ ngày mai, ngân sách 1 triệu mỗi ngày"), default);
        var processor = new AssistantProcessor(f.Db, f.Session(), provider, f.Provider, provider, f.Notifications,
            NullLogger<AssistantProcessor>.Instance);
        await processor.ProcessMessageAsync(message.Id, default);
        var result = await f.Service().GetMessageAsync(conversation.Id, message.Id, 1, default);
        result.Status.Should().Be("Completed");
        result.Answer!.Outcome.Should().Be("partial");
        result.Answer.Cards.Should().ContainSingle().Which.Data.GetProperty("items")[0].GetProperty("id").GetInt32().Should().Be(71);
        result.Answer.Content.Should().Contain("xe").And.NotContain("hệ thống").And.NotContain("AI");
    }

    [Fact]
    public async Task Unsafe_model_output_is_not_disguised_as_a_provider_outage()
    {
        await using var f = await AssistantTestFixture.CreateAsync();
        var provider = new SearchWithBrokenCompletion("AI_INVALID_SOURCE", policy: true);
        var conversation = await f.Service().CreateAsync(1, default);
        var message = await f.Service().SendAsync(conversation.Id, 1, new(Guid.NewGuid(), "Tìm xe 7 chỗ"), default);
        await new AssistantProcessor(f.Db, f.Session(), provider, f.Provider, provider, f.Notifications,
            NullLogger<AssistantProcessor>.Instance).ProcessMessageAsync(message.Id, default);
        var result = await f.Service().GetMessageAsync(conversation.Id, message.Id, 1, default);
        result.Status.Should().Be("Failed"); result.ErrorCode.Should().Be("AI_INVALID_SOURCE");
        var history = await f.Service().HistoryAsync(conversation.Id, 1, false, 1, 50, default);
        history.Items.Single(x => x.Role == "user").ErrorCode.Should().Be("AI_INVALID_SOURCE");
    }

    private sealed class SearchWithBrokenCompletion(string code, bool empty = false, JsonElement? period = null, bool policy = false, bool unavailable = false, string? fallbackReason = null, JsonElement? appliedFilters = null) : IAssistantAiClient, IAssistantTools
    {
        public int CompletionCalls { get; private set; }
        public IReadOnlyList<AssistantHistoryItem>? LastHistory { get; private set; }
        public Task<AssistantPlan> PlanAsync(IReadOnlyList<AssistantHistoryItem> history, CancellationToken ct)
        {
            LastHistory = history;
            return Task.FromResult(new AssistantPlan("xe", [new("vehicles.search", JsonSerializer.SerializeToElement(new { seatCount = "7", dailyPriceTo = 1000000 }))]) { RentalPeriod = period, PolicyQuery = policy ? "giấy tờ thuê xe" : null });
        }
        public Task<AssistantCompletion> CompleteAsync(AssistantGenerationRequest request, CancellationToken ct)
        {
            CompletionCalls++;
            throw new AssistantProviderException(code);
        }
        public Task<AssistantToolResult> ExecuteAsync(long userId, AssistantToolCall call, CancellationToken ct) =>
            Task.FromResult(new AssistantToolResult(call.Name, JsonSerializer.SerializeToElement(new { lookupStatus = unavailable ? "unavailable" : "success", availabilityChecked = false, fallbackReason, appliedFilters,
                items = new[] { new { id = 71, brandName = "Toyota", modelName = "Veloz", seatCount = 7, pricePerDay = 900000 } }.Take(empty ? 0 : 1).ToArray() })));
    }
}
