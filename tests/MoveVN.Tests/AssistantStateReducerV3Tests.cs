using System.Net;
using System.Text;
using System.Text.Json;
using System.Text.Json.Nodes;
using Microsoft.Extensions.Configuration;
using MoveVN.Application.Modules.Assistant;
using MoveVN.Infrastructure.Services.Assistant;

namespace MoveVN.Tests;

public class AssistantStateReducerV3Tests
{
    [Fact]
    public void Changed_seats_preserve_dates_budget_and_provenance()
    {
        var state = new ConversationState { ActiveFilters = JsonNode.Parse("""{"seatCount":"5","dailyPriceTo":700000,"startDate":"2026-11-02T08:00:00+07:00"}""")!.AsObject() };
        var dateEvidence = new SlotEvidence("user_explicit", "DateOnly", Guid.NewGuid(), 1, "2/11", DateTime.UtcNow);
        state.SlotEvidence["startDate"] = dateEvidence;
        var message = Guid.NewGuid();
        AssistantStateReducer.Apply(state, JsonNode.Parse("""{"seatCount":"7"}""")!.AsObject(), "7 chỗ thì sao", message, 2);
        Assert.Equal(7, state.ActiveFilters["seatsMin"]!.GetValue<int>());
        Assert.Equal(700000, state.ActiveFilters["dailyPriceTo"]!.GetValue<int>());
        Assert.Same(dateEvidence, state.SlotEvidence["startAt"]);
        Assert.Equal(message, state.SlotEvidence["seatsMin"].SourceMessageId);
        Assert.Equal("user_provided", state.SlotEvidence["seatsMin"].Origin);
        Assert.Equal("Confirmed", state.SlotEvidence["seatsMin"].Confirmation);
    }

    [Fact]
    public void Model_claimed_explicit_evidence_cannot_set_unmentioned_value()
    {
        var state = new ConversationState { ActiveFilters = new() { ["seatCount"] = "7" } };
        state.SlotEvidence["seatCount"] = new("user_explicit", "Confirmed", null, 1, "7 chỗ", DateTime.UtcNow);
        AssistantStateReducer.Apply(state, new() { ["seatCount"] = "4", ["keyword"] = "SUV" }, "Tìm xe ở Đà Lạt",
            evidence: JsonNode.Parse("""{"seatCount":{"origin":"user_explicit","evidence_text":"Đà Lạt"},"keyword":{"origin":"user_explicit","evidence_text":"Tìm xe"}}""")!.AsObject());
        Assert.Equal(7, state.ActiveFilters["seatsMin"]!.GetValue<int>());
        Assert.Null(state.ActiveFilters["keyword"]);
        Assert.NotNull(state.InferredCandidates["seatsMin"]);
    }

    [Fact]
    public void Explicit_null_only_clears_requested_filter()
    {
        var state = new ConversationState { ActiveFilters = new() { ["dailyPriceTo"] = 700000, ["seatCount"] = "7" } };
        AssistantStateReducer.Apply(state, new() { ["dailyPriceTo"] = null, ["seatCount"] = null }, "Bỏ giới hạn giá nhé");
        Assert.Null(state.ActiveFilters["dailyPriceTo"]);
        Assert.Equal(7, state.ActiveFilters["seatsMin"]!.GetValue<int>());
    }

    [Fact]
    public void Ambiguous_date_edit_does_not_change_either_date()
    {
        var state = new ConversationState { ActiveFilters = new() { ["startDate"] = "2026-11-06T08:00:00+07:00", ["endDate"] = "2026-11-09T08:00:00+07:00" } };
        AssistantStateReducer.Apply(state, new() { ["startDate"] = "2026-11-08T08:00:00+07:00" }, "Đổi ngày 8");
        Assert.Equal("2026-11-06T08:00:00+07:00", state.ActiveFilters["startAt"]!.GetValue<string>());
    }

    [Fact]
    public void Derived_extension_is_computed_from_existing_end_and_literal_duration()
    {
        var state = new ConversationState { ActiveFilters = new() { ["startDate"] = "2026-11-06T08:00:00+07:00", ["endDate"] = "2026-11-09T08:00:00+07:00" } };
        AssistantStateReducer.Apply(state, new() { ["endDate"] = "2026-11-10T08:00:00+07:00" }, "Thuê thêm 1 ngày");
        Assert.Equal("2026-11-10T08:00:00+07:00", state.ActiveFilters["endAt"]!.GetValue<string>());
        Assert.Equal("inferred", state.SlotEvidence["endAt"].Origin);
        Assert.Equal("Unconfirmed", state.SlotEvidence["endAt"].Confirmation);
    }

    [Fact]
    public void Unknown_vehicle_id_does_not_replace_known_focus()
    {
        var state = new ConversationState { FocusVehicleId = 11, ShownVehicles = [new(1, 11, 500000), new(2, 22, 600000)] };
        AssistantStateReducer.Apply(state, new() { ["focusVehicleId"] = 99 }, "chiếc thứ hai");
        Assert.Equal(11, state.FocusVehicleId);
        AssistantStateReducer.Apply(state, new() { ["focusVehicleId"] = 22 }, "chiếc thứ hai");
        Assert.Equal(22, state.FocusVehicleId);
    }

    [Fact]
    public void Clearing_price_in_a_mixed_message_does_not_clear_seats_mentioned_to_preserve()
    {
        var state = new ConversationState { ActiveFilters = new() { ["dailyPriceTo"] = 700000, ["seatCount"] = "7" } };
        AssistantStateReducer.Apply(state, new() { ["dailyPriceTo"] = null, ["seatCount"] = null }, "Bỏ giới hạn giá, nhưng vẫn giữ 7 chỗ");
        Assert.Null(state.ActiveFilters["dailyPriceTo"]);
        Assert.Equal(7, state.ActiveFilters["seatsMin"]!.GetValue<int>());
    }

    [Fact]
    public void Newly_explicit_date_with_assumed_hour_is_not_confirmed_booking_time()
    {
        var state = new ConversationState();
        AssistantStateReducer.Apply(state, new() { ["startDate"] = "2026-11-06T08:00:00+07:00" }, "Nhận xe 2026-11-06");
        Assert.Equal("Unconfirmed", state.SlotEvidence["startAt"].Confirmation);
        Assert.Equal("DateOnly", state.SlotEvidence["startAt"].Precision);
        AssistantStateReducer.Apply(state, new() { ["startDate"] = "2026-11-06T10:00:00+07:00" }, "Đổi giờ nhận sang 10h");
        Assert.Equal("Confirmed", state.SlotEvidence["startAt"].Confirmation);
        Assert.Null(state.SlotEvidence["startAt"].Precision);
    }

    [Fact]
    public void Relative_dates_use_original_accepted_at_in_vietnam_and_invalid_ranges_are_not_applied()
    {
        var state = new ConversationState();
        AssistantStateReducer.Apply(state, new() { ["startDate"] = "2026-10-29T08:00:00+07:00" }, "Mai nhận xe",
            acceptedAt: new DateTime(2026, 10, 27, 17, 0, 0, DateTimeKind.Utc));
        Assert.Equal("2026-10-29T08:00:00+07:00", state.ActiveFilters["startAt"]!.GetValue<string>());
        AssistantStateReducer.Apply(state, new() { ["endDate"] = "2026-10-28T08:00:00+07:00" }, "Trả xe 28/10/2026");
        Assert.Null(state.ActiveFilters["endAt"]);
    }

    [Theory]
    [InlineData("dailyPriceTo", "max_price")]
    [InlineData("priceFrom", "min_price")]
    [InlineData("priceTo", "budget")]
    public async Task Whole_vnd_amounts_with_decimal_storage_are_sent_as_integer_nlu_money(string filter, string slot)
    {
        var handler = new Stub(async request => {
            using var sent = JsonDocument.Parse(await request.Content!.ReadAsStringAsync());
            var amount = sent.RootElement.GetProperty("state").GetProperty(slot);
            Assert.True(amount.TryGetInt32(out var money), "The strict Python Money contract requires an integer JSON token.");
            Assert.Equal(1500000, money);
            return new(HttpStatusCode.OK) { Content = new StringContent("""{"intent":"SEARCH_CAR","context_updates":{}}""", Encoding.UTF8, "application/json") };
        });
        var config = new ConfigurationBuilder().AddInMemoryCollection(new Dictionary<string, string?> {
            ["Assistant:BaseUrl"] = "http://127.0.0.1:8001", ["Assistant:ApiKey"] = "test-internal" }).Build();
        var state = new ConversationState { ActiveFilters = new() { [filter] = 1500000.0m } };
        await new AssistantNluClient(new Factory(handler), config).UnderstandAsync(state, [new("user", "Tìm xe ở Đà Nẵng")], default);
    }

    [Fact]
    public async Task Nlu_client_uses_isolated_internal_contract_and_independent_state_proof()
    {
        string? sent = null;
        var handler = new Stub(async request => {
            Assert.Equal("/assistant/understand", request.RequestUri!.AbsolutePath);
            Assert.Equal("test-internal", request.Headers.GetValues("X-API-Key").Single());
            Assert.InRange(int.Parse(request.Headers.GetValues("X-Assistant-Budget-Ms").Single()), 1, 6000);
            sent = await request.Content!.ReadAsStringAsync();
            return new(HttpStatusCode.OK) { Content = new StringContent("""{"intent":"SEARCH_CAR","confidence":0.99,"context_updates":{"seat_count":7,"max_price":100000},"slot_evidence":{"seat_count":{"origin":"user_explicit","evidence_text":"7 chỗ"}}}""", Encoding.UTF8, "application/json") };
        });
        var config = new ConfigurationBuilder().AddInMemoryCollection(new Dictionary<string, string?> {
            ["Assistant:BaseUrl"] = "http://127.0.0.1:8001", ["Assistant:ApiKey"] = "test-internal" }).Build();
        using var execution = new AssistantTurnExecution(Guid.NewGuid(), Guid.NewGuid(), 1, Guid.NewGuid(), 2,
            DateTime.UtcNow, DateTime.UtcNow.AddSeconds(60), 0, null, 0);
        var state = new ConversationState { ActiveFilters = new() { ["dailyPriceTo"] = 700000 } };
        await new AssistantNluClient(new Factory(handler), config).UnderstandAsync(state, [new("user", "7 chỗ thì sao")], default);
        Assert.Equal(7, state.ActiveFilters["seatsMin"]!.GetValue<int>());
        Assert.Equal(700000, state.ActiveFilters["dailyPriceTo"]!.GetValue<int>());
        Assert.Contains("current_date", sent);
        ToolRegistry.Validate(JsonSerializer.SerializeToElement(state.ActiveFilters), ToolRegistry.Schemas("Customer").Single(schema => schema.Name == "vehicles.search").Parameters);
        Assert.False(state.ActiveFilters.ContainsKey("seatCount"));
    }

    [Fact]
    public void Legacy_state_and_provenance_are_migrated_to_valid_native_search_shape()
    {
        var state = new ConversationState { ActiveFilters = new() { ["startDate"] = "2026-11-06T08:00:00+07:00",
            ["endDate"] = "2026-11-09T08:00:00+07:00", ["seatCount"] = "7", ["unsupportedAlias"] = "ignored" } };
        var proof = new SlotEvidence("user_explicit", "DateOnly", Guid.NewGuid(), 1, "6/11 đến 9/11", DateTime.UtcNow);
        state.SlotEvidence["startDate"] = proof;
        AssistantStateReducer.Apply(state, new(), "hello");
        ToolRegistry.Validate(JsonSerializer.SerializeToElement(state.ActiveFilters), ToolRegistry.Schemas("Customer").Single(schema => schema.Name == "vehicles.search").Parameters);
        Assert.Equal(7, state.ActiveFilters["seatsMin"]!.GetValue<int>());
        Assert.Same(proof, state.SlotEvidence["startAt"]);
        Assert.False(state.ActiveFilters.ContainsKey("startDate"));
        Assert.False(state.ActiveFilters.ContainsKey("endDate"));
        Assert.False(state.ActiveFilters.ContainsKey("seatCount"));
        Assert.False(state.ActiveFilters.ContainsKey("unsupportedAlias"));
    }

    [Fact]
    public void Native_filter_values_win_over_duplicate_legacy_aliases_without_new_confirmation()
    {
        var state = new ConversationState { ActiveFilters = new() { ["seatsMin"] = 7, ["seatCount"] = "4" } };
        var native = new SlotEvidence("user_explicit", "Confirmed", null, 1, "7 chỗ", DateTime.UtcNow);
        state.SlotEvidence["seatsMin"] = native;
        AssistantStateReducer.Apply(state, new() { ["seatsMin"] = 5 }, "5 chỗ thì sao");
        Assert.Equal(5, state.ActiveFilters["seatsMin"]!.GetValue<int>());
        Assert.False(state.ActiveFilters.ContainsKey("seatCount"));
        ToolRegistry.Validate(JsonSerializer.SerializeToElement(state.ActiveFilters), ToolRegistry.Schemas("Customer").Single(schema => schema.Name == "vehicles.search").Parameters);
    }

    [Fact]
    public void New_evidence_separates_origin_confirmation_and_date_precision()
    {
        var state = new ConversationState();
        AssistantStateReducer.Apply(state, new() { ["seatsMin"] = 7, ["type"] = "Car", ["page"] = 1,
            ["startAt"] = "2026-11-06T08:00:00+07:00" }, "Xe 7 chỗ, nhận ngày 2026-11-06");
        Assert.Equal("user_provided", state.SlotEvidence["seatsMin"].Origin);
        Assert.Equal("system_verified", state.SlotEvidence["type"].Origin);
        Assert.Equal("inferred", state.SlotEvidence["page"].Origin);
        Assert.Equal("Unconfirmed", state.SlotEvidence["page"].Confirmation);
        Assert.Equal("Unconfirmed", state.SlotEvidence["startAt"].Confirmation);
        Assert.Equal("DateOnly", state.SlotEvidence["startAt"].Precision);
        Assert.All(state.SlotEvidence.Values, proof => {
            Assert.Contains(proof.Origin, new[] { "user_provided", "system_verified", "inferred" });
            Assert.Contains(proof.Confirmation, new[] { "Confirmed", "Unconfirmed" });
        });
    }

    [Fact]
    public void Legacy_confirmed_metadata_remains_readable_and_is_not_implicitly_upgraded()
    {
        var state = new ConversationState { ActiveFilters = new() { ["startDate"] = "2026-11-06T10:00:00+07:00" } };
        var legacy = new SlotEvidence("user_explicit", "Confirmed", Guid.NewGuid(), 1, "6/11 lúc 10h", DateTime.UtcNow);
        state.SlotEvidence["startDate"] = legacy;
        AssistantStateReducer.Apply(state, new(), "hello");
        Assert.Same(legacy, state.SlotEvidence["startAt"]);
        Assert.Equal("user_explicit", state.SlotEvidence["startAt"].Origin);
        Assert.Null(state.SlotEvidence["startAt"].Precision);
    }

    [Fact]
    public void Explicitly_confirming_the_same_assumed_hour_updates_only_confirmation_provenance()
    {
        var state = new ConversationState();
        AssistantStateReducer.Apply(state, new() { ["startAt"] = "2026-11-06T08:00:00+07:00" }, "Nhận ngày 2026-11-06");
        Assert.Equal("Unconfirmed", state.SlotEvidence["startAt"].Confirmation);
        AssistantStateReducer.Apply(state, new() { ["startAt"] = "2026-11-06T08:00:00+07:00" }, "Giờ nhận 8h nhé");
        Assert.Equal("Confirmed", state.SlotEvidence["startAt"].Confirmation);
        Assert.Equal("user_provided", state.SlotEvidence["startAt"].Origin);
        Assert.Null(state.SlotEvidence["startAt"].Precision);
        Assert.Equal("2026-11-06T08:00:00+07:00", state.ActiveFilters["startAt"]!.GetValue<string>());
    }

    [Theory]
    [InlineData("17", "true", 17, true)]
    [InlineData(null, null, 0, false)]
    [InlineData("invalid", "true", 0, false)]
    public async Task Nlu_usage_headers_are_counted_and_missing_usage_is_incomplete(string? tokens, string? complete, long expectedTokens, bool expectedComplete)
    {
        using var execution = new AssistantTurnExecution(Guid.NewGuid(), Guid.NewGuid(), 1, Guid.NewGuid(), 2,
            DateTime.UtcNow, DateTime.UtcNow.AddSeconds(60), 0, null, 0);
        var handler = new Stub(request => {
            Assert.Equal(DateTime.SpecifyKind(execution.AcceptedAt, DateTimeKind.Utc).ToString("O"),
                request.Headers.GetValues("X-Assistant-Accepted-At").Single());
            var response = new HttpResponseMessage(HttpStatusCode.OK) { Content = new StringContent(
                """{"intent":"SEARCH_CAR","context_updates":{"seat_count":7}}""", Encoding.UTF8, "application/json") };
            if (tokens != null) response.Headers.TryAddWithoutValidation("X-Assistant-Tokens", tokens);
            if (complete != null) response.Headers.TryAddWithoutValidation("X-Assistant-Usage-Complete", complete);
            return Task.FromResult(response);
        });
        var config = new ConfigurationBuilder().AddInMemoryCollection(new Dictionary<string, string?> {
            ["Assistant:BaseUrl"] = "http://127.0.0.1:8001", ["Assistant:ApiKey"] = "test-internal" }).Build();
        await new AssistantNluClient(new Factory(handler), config).UnderstandAsync(new(), [new("user", "7 chỗ")], default);
        Assert.Equal(expectedTokens, execution.Tokens);
        Assert.Equal(expectedComplete, execution.UsageComplete);
        Assert.Equal(1, execution.UsageResponses);
    }

    [Fact]
    public async Task Failed_nlu_http_attempt_invalidates_an_earlier_complete_usage_measurement()
    {
        using var execution = new AssistantTurnExecution(Guid.NewGuid(), Guid.NewGuid(), 1, Guid.NewGuid(), 2,
            DateTime.UtcNow, DateTime.UtcNow.AddSeconds(60), 0, null, 0);
        using var previous = new HttpResponseMessage(HttpStatusCode.OK);
        previous.Headers.Add("X-Assistant-Tokens", "11");
        previous.Headers.Add("X-Assistant-Usage-Complete", "true");
        execution.RecordUsage(previous);
        var handler = new Stub(_ => throw new HttpRequestException("Synthetic transport failure"));
        var config = new ConfigurationBuilder().AddInMemoryCollection(new Dictionary<string, string?> {
            ["Assistant:BaseUrl"] = "http://127.0.0.1:8001", ["Assistant:ApiKey"] = "test-internal" }).Build();
        var action = () => new AssistantNluClient(new Factory(handler), config).UnderstandAsync(new(), [new("user", "7 chỗ")], default);
        Assert.Equal("AI_PROVIDER_ERROR", (await Assert.ThrowsAsync<AssistantProviderException>(action)).Code);
        Assert.Equal(11, execution.Tokens);
        Assert.False(execution.UsageComplete);
        Assert.Equal(2, execution.UsageResponses);
    }

    [Theory]
    [InlineData("{\"detail\":\"AI_RATE_LIMITED\"}", "AI_RATE_LIMITED")]
    [InlineData("{\"detail\":\"AI_REQUEST_REJECTED\"}", "AI_REQUEST_REJECTED")]
    [InlineData("{\"detail\":\"AI_UNAVAILABLE\"}", "AI_UNAVAILABLE")]
    [InlineData("{\"detail\":\"private provider response\"}", "AI_PROVIDER_ERROR")]
    [InlineData("{\"detail\":[{\"message\":\"private validation\"}]}", "AI_PROVIDER_ERROR")]
    [InlineData("invalid json", "AI_PROVIDER_ERROR")]
    public async Task Internal_nlu_errors_preserve_only_known_machine_codes(string payload, string expected)
    {
        var handler = new Stub(_ => Task.FromResult(new HttpResponseMessage(HttpStatusCode.BadGateway) {
            Content = new StringContent(payload, Encoding.UTF8, "application/json") }));
        var config = new ConfigurationBuilder().AddInMemoryCollection(new Dictionary<string, string?> {
            ["Assistant:BaseUrl"] = "http://127.0.0.1:8001", ["Assistant:ApiKey"] = "test-internal" }).Build();
        var error = await Assert.ThrowsAsync<AssistantProviderException>(() =>
            new AssistantNluClient(new Factory(handler), config).UnderstandAsync(new(), [new("user", "Tìm xe")], default));
        Assert.Equal(expected, error.Code);
    }

    [Fact]
    public void Restated_dates_refresh_stale_evidence_and_clear_weekend_block()
    {
        var oldMessage = Guid.NewGuid();
        var state = new ConversationState
        {
            ActiveFilters = JsonNode.Parse("""{"province":"Da Nang","type":"Car","startAt":"2026-11-27T08:00:00+07:00","seatsMin":7,"endAt":"2026-11-30T08:00:00+07:00","dailyPriceTo":1000000.0}""")!.AsObject()
        };
        state.SlotEvidence["startAt"] = new("inferred", "Unconfirmed", oldMessage, 8, "Ngày mai nhận xe, trả sau 3 ngày nhé", DateTime.UtcNow, "DateOnly");
        state.SlotEvidence["endAt"] = new("inferred", "Unconfirmed", oldMessage, 8, "Ngày mai nhận xe, trả sau 3 ngày nhé", DateTime.UtcNow, "DateOnly");
        state.Memory.BlockedFields.Add(new("dates", "weekend", oldMessage));

        var message = Guid.NewGuid();
        AssistantStateReducer.Apply(state, JsonNode.Parse("""{"startDate":"2026-11-27T08:00:00+07:00","endDate":"2026-11-28T08:00:00+07:00"}""")!.AsObject(),
            "ngày 27/11 đến 28/11", message, 12, acceptedAt: new DateTime(2026, 11, 26, 0, 0, 0, DateTimeKind.Utc));

        Assert.Equal("2026-11-28T08:00:00+07:00", state.ActiveFilters["endAt"]!.GetValue<string>());
        Assert.Equal(message, state.SlotEvidence["startAt"].SourceMessageId);
        AssistantConversationObligations.ResolveEvidencedFields(state, message);
        Assert.DoesNotContain(state.Memory.BlockedFields, field => field.Field == "dates");
    }

    [Fact]
    public void Retargeting_province_drops_prior_budget()
    {
        var state = new ConversationState
        {
            ActiveFilters = JsonNode.Parse("""{"province":"Ha Noi","type":"Car","dailyPriceTo":1000000.0}""")!.AsObject()
        };
        state.SlotEvidence["dailyPriceTo"] = new("user_provided", "Confirmed", Guid.NewGuid(), 10, "dưới 1 triệu một ngày", DateTime.UtcNow);

        AssistantStateReducer.Apply(state, new() { ["province"] = "Da Nang" }, "có xe 7 chỗ ở đà nẵng vào ngày mai không", Guid.NewGuid(), 11,
            acceptedAt: new DateTime(2026, 11, 26, 0, 0, 0, DateTimeKind.Utc));

        Assert.Equal("Da Nang", state.ActiveFilters["province"]!.GetValue<string>());
        Assert.Null(state.ActiveFilters["dailyPriceTo"]);
        Assert.False(state.SlotEvidence.ContainsKey("dailyPriceTo"));
    }

    private sealed class Factory(HttpMessageHandler handler) : IHttpClientFactory
    {
        public HttpClient CreateClient(string name) => new(handler, disposeHandler: false);
    }
    private sealed class Stub(Func<HttpRequestMessage, Task<HttpResponseMessage>> respond) : HttpMessageHandler
    {
        protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken) => respond(request);
    }
}
