using System.Net;
using System.Net.Http.Json;
using System.Text.Json;
using Microsoft.Extensions.Configuration;
using MoveVN.Application.Modules.Assistant;
using MoveVN.Infrastructure.Services.Assistant;

namespace MoveVN.Tests;

public sealed class AssistantVehicleChangeTests
{
    private static readonly DateTime Now = new(2026, 12, 14, 0, 0, 0, DateTimeKind.Utc);

    private static ConversationState Trip()
    {
        var state = new ConversationState { SelectedVehicle = new(42, "Toyota Fortuner"), FocusVehicleId = 42,
            ShownVehicles = [new(1, 42, 100, "Toyota Fortuner"), new(2, 77, 200, "VinFast VF 3")] };
        state.ActiveFilters["keyword"] = "Fortuner";
        state.ActiveFilters["page"] = 3;
        state.ActiveFilters["province"] = "Đà Nẵng";
        state.ActiveFilters["priceTo"] = 800000;
        const string evidence = "Thuê từ 8h 15/12 đến 8h 16/12, giao xe tới 72 Núi Thành";
        AssistantRentalUnderstanding.Apply(state, JsonSerializer.SerializeToElement(new {
            pickupDate = new { value = "2026-12-15", evidence }, returnDate = new { value = "2026-12-16", evidence },
            pickupTime = new { value = "08:00", evidence }, returnTime = new { value = "08:00", evidence },
            pickupMode = new { value = "delivery", evidence }, pickupAddress = new { value = "72 Núi Thành", evidence }
        }), evidence, Guid.NewGuid(), 1, Now);
        state.BookingProgress!.PickupLatitude = 16.1m;
        state.BookingProgress.PickupLongitude = 108m;
        return state;
    }

    [Theory]
    [InlineData("Đổi sang xe khác ở đây có vf3 không")]
    [InlineData("Đổi sang xe khác , ở đây có vf3 k")]
    [InlineData("Tôi muốn tìm xe vf3")]
    [InlineData("Có VF-3 không?")]
    [InlineData("Đổi sang xe khác ở đây có VinFast VF 3 không")]
    public void Browsing_a_different_model_keeps_the_trip_and_requires_a_new_choice(string message)
    {
        var state = Trip();
        var before = AssistantRentalUnderstanding.DraftPatch(state)!.Value;
        var filters = AssistantBookingFlowService.QuoteFilters(state);
        var plan = new AssistantPlan("VF3", [new("vehicles.search", JsonSerializer.SerializeToElement(new { keyword = "VF3" }))])
            { Intent = "BOOKING_REQUEST" };
        Assert.False(AssistantVehicleSelection.ShouldQuote(plan));
        Assert.Equal(42, AssistantVehicleSelection.Resolve(state, message, null));
        AssistantStateReducer.Apply(state, new() { ["keyword"] = "VF3", ["page"] = 3 }, message, Guid.NewGuid(), 2, acceptedAt: Now);
        Assert.Equal("VF3", state.ActiveFilters["keyword"]!.ToString());
        Assert.Null(state.ActiveFilters["page"]);
        Assert.Equal(filters, AssistantBookingFlowService.QuoteFilters(state));
        Assert.Equal(before.GetRawText(), AssistantRentalUnderstanding.DraftPatch(state)!.Value.GetRawText());
        Assert.Equal(77, AssistantVehicleSelection.Resolve(state, "Tôi chọn xe thứ hai", null));
        AssistantVehicleSelection.Set(state, new(77, "VinFast VF 3"));
        var after = AssistantRentalUnderstanding.DraftPatch(state)!.Value;
        Assert.Equal(77, after.GetProperty("vehicleId").GetInt64());
        foreach (var key in new[] { "startAt", "endAt", "pickupMode", "pickupAddress", "pickupLatitude", "pickupLongitude" })
            Assert.Equal(before.GetProperty(key).GetRawText(), after.GetProperty(key).GetRawText());
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public void New_model_in_a_follow_up_replaces_the_previous_semantic_query(bool fromPlanner)
    {
        var state = Trip();
        state.SearchQuery = "Fortuner";
        state.SearchQueryMessageId = Guid.NewGuid();
        const string latest = "Còn xe khác như VF3 không";
        var messageId = Guid.NewGuid();
        AssistantStateReducer.Apply(state, new() { ["keyword"] = "VF3" }, latest, messageId, 2, acceptedAt: Now);
        Assert.Null(state.ActiveFilters["page"]);
        Assert.Null(state.SearchQueryMessageId);
        if (fromPlanner)
        {
            AssistantSearchContext.Prepare(state, "VF3", latest, messageId);
            Assert.Equal(messageId, state.SearchQueryMessageId);
            Assert.Equal("VF3", state.SearchQuery);
        }
        var query = AssistantSearchContext.Query(state, "VF3", latest);
        Assert.Contains("VF3", query);
        Assert.DoesNotContain("Fortuner", query);
        Assert.Equal(query, AssistantSearchContext.Query(state, "VF3", "Xem thêm"));
    }

    [Theory]
    [InlineData("Tìm VF30")]
    [InlineData("Không lấy VF3")]
    [InlineData("Đổi sang xe khác")]
    public void Unsupported_keyword_cannot_replace_an_active_filter(string text)
    {
        var state = Trip();
        AssistantStateReducer.Apply(state, new() { ["keyword"] = "VF3" }, text, Guid.NewGuid(), 2, acceptedAt: Now);
        Assert.Equal("Fortuner", state.ActiveFilters["keyword"]!.ToString());
        Assert.Equal("3", state.ActiveFilters["page"]!.ToString());
    }

    [Theory]
    [InlineData("xe 5 chỗ")]
    [InlineData("thứ hai")]
    [InlineData("Nhận xe thứ hai lúc 8h")]
    [InlineData("thuê xe 2 ngày")]
    [InlineData("trả xe 8 giờ")]
    [InlineData("xe hai cầu")]
    [InlineData("so sánh xe thứ hai với Fortuner")]
    [InlineData("không chọn xe thứ hai")]
    public void Non_selection_keeps_the_original_vehicle(string text)
        => Assert.Equal(42, AssistantVehicleSelection.Resolve(Trip(), text, null));

    [Fact]
    public void Details_are_not_a_choice_and_clear_never_cancels_a_real_booking()
    {
        var state = Trip();
        state.LastIntent = "VEHICLE_DETAIL";
        state.ActiveBookingId = 25;
        AssistantVehicleSelection.ObserveDetail(state, JsonSerializer.SerializeToElement(new { id = 77, brandName = "VinFast", modelName = "VF 3" }), "VinFast VF 3 thế nào?");
        Assert.Equal(42, state.SelectedVehicle!.Id);
        Assert.Equal(77, AssistantVehicleSelection.Resolve(state, "Chọn VinFast VF 3", null));
        Assert.True(AssistantVehicleSelection.IsClear("bỏ chọn xe"));
        AssistantVehicleSelection.Clear(state);
        Assert.Null(state.SelectedVehicle);
        Assert.Null(state.BookingProgress);
        Assert.Null(AssistantVehicleSelection.Resolve(state, "xe nào đẹp", new(42)));
        Assert.Equal(25, state.ActiveBookingId);
    }

    [Fact]
    public void Editing_address_discards_old_coordinates_and_editing_date_preserves_time()
    {
        var state = Trip();
        var before = AssistantBookingFlowService.QuoteFilters(state);
        const string evidence = "Giao đến 31 Lê Lợi và đổi ngày trả sang 17/12";
        AssistantRentalUnderstanding.Apply(state, JsonSerializer.SerializeToElement(new {
            pickupAddress = new { value = "31 Lê Lợi", evidence }, returnDate = new { value = "2026-12-17", evidence }
        }), evidence, Guid.NewGuid(), 2, Now);
        Assert.NotEqual(before, AssistantBookingFlowService.QuoteFilters(state));
        var trip = state.BookingProgress!;
        Assert.Null(trip.PickupLatitude);
        Assert.Null(trip.PickupLongitude);
        Assert.Equal("31 Lê Lợi", trip.PickupAddress);
        Assert.Equal("08:00", trip.ReturnTime);
        Assert.Equal("2026-12-17", trip.ReturnDate);
    }

    [Theory]
    [InlineData("GET_CAR_DETAILS", 42)]
    [InlineData("CHECK_AVAILABILITY", 42)]
    [InlineData("CALCULATE_PRICE", 42)]
    [InlineData("CREATE_BOOKING", 77)]
    public async Task Nlu_distinguishes_examining_an_option_from_selecting_it(string action, long selectedId)
    {
        var state = Trip();
        var text = action == "CREATE_BOOKING" ? "Đặt xe VinFast VF 3" : "Xem thông tin VinFast VF 3";
        var config = new ConfigurationBuilder().AddInMemoryCollection(new Dictionary<string, string?> {
            ["Assistant:BaseUrl"] = "https://ai.test.invalid", ["Assistant:ApiKey"] = "test-only" }).Build();
        var result = await new AssistantNluClient(new NluReply(action), config).UnderstandAsync(state,
            [new("user", text) { MessageId = Guid.NewGuid() }], default);
        AssistantVehicleSelection.RestoreFocus(result);
        Assert.Equal(selectedId, result.SelectedVehicle!.Id);
        Assert.Equal(selectedId, result.FocusVehicleId);
        Assert.Equal(selectedId, result.BookingProgress!.VehicleId);
        Assert.Equal("08:00", result.BookingProgress.PickupTime);
    }

    private sealed class NluReply(string action) : HttpMessageHandler, IHttpClientFactory
    {
        public HttpClient CreateClient(string name) => new(this);
        protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken ct)
            => Task.FromResult(new HttpResponseMessage(HttpStatusCode.OK) { Content = JsonContent.Create(new {
                action, context_updates = new { car_id = 77 },
                slot_evidence = new { car_id = new { origin = "user_provided", evidence_text = "VinFast VF 3" } }
            }) });
    }

    [Fact]
    public void A_search_only_allows_browsing_and_does_not_affect_other_support_tools()
    {
        var blocked = ToolRegistry.Schemas("Customer").Select(tool => tool.Name)
            .Where(AssistantVehicleSelection.RequiresChoiceAfterSearch).Order().ToArray();
        Assert.Equal(new[] { "booking.draft.discard", "booking.draft.prepare", "booking.draft.update", "pricing.quote", "promotions.validate" }, blocked);
    }

    [Theory]
    [InlineData("AI_INVALID_RESPONSE", "Collecting", "vi")]
    [InlineData("AI_CALL_BUDGET_EXCEEDED", "AwaitingConfirm", "en")]
    [InlineData("AI_INVALID_RESPONSE", "ReadyToQuote", "vi")]
    public void Plan_errors_clarify_only_open_drafts_and_never_offer_an_action(string code, string status, string locale)
    {
        var draft = new DraftResponse(Guid.NewGuid(), 3, status, new(), [], null, null, null, null, Now.AddMinutes(1));
        AssistantAnswer? Recover(DraftResponse? value) => AssistantBookingFlowService.RecoverPlan("Plan", code, value, locale, Now);
        var answer = Recover(draft)!;
        Assert.Equal("clarification", answer.Outcome);
        Assert.Contains(locale == "vi" ? "dòng xe khác" : "another model", answer.Content);
        Assert.Empty(answer.Actions);
        Assert.Empty(answer.Cards);
        Assert.Null(Recover(null));
        Assert.Null(Recover(draft with { ExpiresAt = Now }));
        Assert.Null(Recover(draft with { BookingId = 10 }));
        Assert.Null(Recover(draft with { Status = "Cancelled" }));
        Assert.Null(AssistantBookingFlowService.RecoverPlan("Tools", code, draft, locale, Now));
        Assert.Null(AssistantBookingFlowService.RecoverPlan("Plan", "AI_TIMEOUT", draft, locale, Now));
    }
}
