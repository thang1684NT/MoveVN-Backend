using System.Text.Json;
using MoveVN.Application.Modules.Assistant;
using MoveVN.Infrastructure.Services.Assistant;

namespace MoveVN.Tests;

public sealed class AssistantRentalTurnTests
{
    private static readonly DateTime Now = new(2026, 12, 16, 10, 0, 0, DateTimeKind.Utc);

    private static ConversationState Trip()
    {
        var state = new ConversationState { FocusVehicleId = 24, SelectedVehicle = new(24, "VinFast VF 3"), ReplyLocale = "vi" };
        const string text = "tôi muốn thuê xe từ ngày 20 giờ hôm nay , trả vào 8 giờ 18/12";
        AssistantRentalUnderstanding.Apply(state, Patch(text, ("pickupDate", "2026-12-16"), ("pickupTime", "20:00"),
            ("returnDate", "2026-12-18"), ("returnTime", "08:00")), text, Guid.NewGuid(), 1, Now);
        return state;
    }

    private static JsonElement Patch(string evidence, params (string Field, string Value)[] fields) =>
        JsonSerializer.SerializeToElement(fields.ToDictionary(field => field.Field, field => new { value = field.Value, evidence }));

    [Theory]
    [InlineData("Tôi muốn giao xe", "delivery")]
    [InlineData("Tôi tự đến nhận xe", "self_pickup")]
    [InlineData("I need delivery", "delivery")]
    [InlineData("I will collect it", "self_pickup")]
    [InlineData("I want delivery", "delivery")]
    [InlineData("I will pick up the car", "self_pickup")]
    public async Task Existing_quick_reply_keeps_the_trip_without_calling_a_model_or_draft(string text, string mode)
    {
        var state = Trip();
        var before = AssistantBookingContinuation.ProgressPeriod(state.BookingProgress!);
        var id = Guid.NewGuid();
        Assert.True(AssistantRentalTurn.TryPickupMode(state, text, id, 2, Now));
        Assert.Equal(mode, state.BookingProgress!.PickupMode);
        Assert.Equal(id, state.BookingProgress.Evidence["pickupMode"].SourceMessageId);
        Assert.Equal(before, AssistantBookingContinuation.ProgressPeriod(state.BookingProgress));
        Assert.True(AssistantRentalTurn.CanRender(state, id));
        var answer = AssistantBookingContinuation.FormAnswer(state, "vi");
        Assert.True(answer.PolicyVerified);
        if (mode == "delivery")
        {
            var result = await new AssistantBookingFlowService(new DraftStub()).ContinueAsync(answer, state, Guid.NewGuid(), 1, default);
            Assert.Equal("BOOKING_ADDRESS_REQUIRED", result.ReasonCode);
            Assert.Contains("địa chỉ", result.Content);
            Assert.DoesNotContain("hay muốn giao xe", result.Content);
        }
    }

    [Theory]
    [InlineData("Tôi muốn giao xe ở 40tiểu la, hòa cường, đà nẵng")]
    [InlineData("Tôi muốn giao xe và cần GPLX gì?")]
    [InlineData("Không muốn giao xe")]
    public void Free_text_and_mixed_requests_stay_with_semantic_understanding(string text)
    {
        var state = Trip();
        Assert.False(AssistantRentalTurn.TryPickupMode(state, text, Guid.NewGuid(), 2, Now));
        Assert.Null(state.BookingProgress!.PickupMode);
    }

    [Theory]
    [InlineData("43 tiểu la , hòa cường , Đà nẵng")]
    [InlineData("tôi muốn giao xe ở 40tiểu la  , hòa cường , đà nẵng")]
    public async Task Evidenced_address_fills_the_form_once_then_requests_location_confirmation(string text)
    {
        var state = Trip();
        AssistantRentalTurn.TryPickupMode(state, "Tôi muốn giao xe", Guid.NewGuid(), 2, Now);
        var id = Guid.NewGuid();
        var address = text.StartsWith("tôi") ? "40tiểu la  , hòa cường , đà nẵng" : text;
        AssistantRentalUnderstanding.Apply(state, Patch(text, ("pickupAddress", address)), text, id, 3, Now);
        var plan = new AssistantPlan(text, [new("vehicles.detail", JsonSerializer.SerializeToElement(new { id = 24 }))]) { Intent = "BOOKING_REQUEST" };
        Assert.True(AssistantRentalTurn.CanRender(state, plan, id));
        Assert.False(AssistantRentalTurn.CanRender(state, plan with { PolicyQuery = "GPLX" }, id));
        Assert.False(AssistantRentalTurn.CanRender(state, plan with { Tools = [new("vehicles.search", JsonSerializer.SerializeToElement(new { keyword = "VF8" }))] }, id));
        var drafts = new DraftStub();
        var answer = await new AssistantBookingFlowService(drafts).ContinueAsync(
            AssistantBookingContinuation.FormAnswer(state, "vi"), state, Guid.NewGuid(), 1, default);
        Assert.Equal("BOOKING_LOCATION_REQUIRED", answer.ReasonCode);
        Assert.Equal(address, Assert.Single(answer.Blocks).Data.GetProperty("query").GetString());
        Assert.Equal("addressCard", answer.Blocks[0].Type);
        Assert.Equal(1, drafts.Patches);
        Assert.Equal(address, drafts.LastPatch.GetProperty("pickupAddress").GetString());
        Assert.Equal("delivery", drafts.LastPatch.GetProperty("pickupMode").GetString());
        Assert.Null(state.BookingProgress!.PickupLatitude);
        Assert.Empty(answer.Actions);
    }

    [Fact]
    public void Existing_booking_and_stale_or_unrelated_evidence_cannot_take_the_form_path()
    {
        var state = Trip();
        Assert.False(AssistantRentalTurn.CanRender(state, Guid.NewGuid()));
        state.ActiveBookingId = 99;
        Assert.False(AssistantRentalTurn.TryPickupMode(state, "Tôi muốn giao xe", Guid.NewGuid(), 2, Now));
    }

    private sealed class DraftStub : IAssistantDraftService
    {
        public int Patches { get; private set; }
        public JsonElement LastPatch { get; private set; }
        public Task<DraftResponse?> GetAsync(Guid conversationId, long userId, CancellationToken ct) => Task.FromResult<DraftResponse?>(null);
        public Task<DraftResponse> PatchAsync(Guid conversationId, long userId, int? version, JsonElement patch, CancellationToken ct, Guid? operationId = null)
        {
            Patches++;
            LastPatch = patch;
            return Task.FromResult(new DraftResponse(Guid.NewGuid(), 1, "Collecting", new(), ["pickupCoordinates"], null, null, null, null, Now.AddHours(1)));
        }
        public Task<DraftResponse> PrepareAsync(Guid conversationId, long userId, int? version, CancellationToken ct, Guid? operationId = null) => throw new InvalidOperationException("No quote before address confirmation");
        public Task<ConfirmActionResponse> ConfirmAsync(string token, long userId, ConfirmActionRequest request, CancellationToken ct, Guid? operationId = null) => throw new InvalidOperationException("Must never confirm a booking");
        public Task<object> PaymentLinkAsync(Guid conversationId, long userId, CancellationToken ct, Guid? operationId = null) => throw new NotSupportedException();
        public Task<object> PaymentStatusAsync(long bookingId, long userId, CancellationToken ct) => throw new NotSupportedException();
    }
}
