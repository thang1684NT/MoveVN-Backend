using System.Text.Json;
using MoveVN.Application.Common.Exceptions;
using MoveVN.Application.Modules.Assistant;
using MoveVN.Infrastructure.Services.Assistant;

namespace MoveVN.Tests;

public sealed class AssistantAddressContinuationTests
{
    private const string ContinueVi = "Tiếp tục đặt xe với địa chỉ vừa xác nhận";
    private const string ContinueEn = "Continue booking with the confirmed address";
    private static readonly DateTime Now = new(2026, 12, 14, 9, 0, 0, DateTimeKind.Utc);

    [Theory]
    [InlineData(ContinueVi, "pickup")]
    [InlineData(ContinueEn, "pickup")]
    [InlineData(ContinueVi, "return")]
    [InlineData(ContinueEn, "return")]
    public async Task Accepted_form_prepares_the_seen_version_once_without_repatching_or_confirming(string message, string field)
    {
        var (state, draft, prior) = Ready(field);
        var drafts = new QuoteStub(draft);
        Assert.True(AssistantAddressContinuation.CanContinue(message, state, draft, 8, prior, Now));
        var result = await new AssistantBookingFlowService(drafts).ContinueAddressAsync(draft, state, Guid.NewGuid(), 42, default);
        Assert.Equal([8], drafts.Versions);
        Assert.Equal("BOOKING_READY", result.ReasonCode);
        Assert.Equal("confirmCard", Assert.Single(result.Blocks).Type);
        Assert.Equal(prior.RentalPeriod, result.RentalPeriod);
    }

    [Fact]
    public async Task Second_address_still_needs_its_own_confirmation_before_a_quote()
    {
        var (state, draft, prior) = Ready();
        state.BookingProgress!.ReturnAddress = draft.Slots.ReturnAddress = "77 Núi Thành";
        draft = draft with { Status = "Collecting", Missing = ["returnCoordinates"] };
        var drafts = new QuoteStub(draft);
        Assert.True(AssistantAddressContinuation.CanContinue(ContinueVi, state, draft, 8, prior, Now));
        var result = await new AssistantBookingFlowService(drafts).ContinueAddressAsync(draft, state, Guid.NewGuid(), 42, default);
        var card = Assert.Single(result.Blocks);
        Assert.Equal("addressCard", card.Type);
        Assert.Equal("return", card.Data.GetProperty("field").GetString());
        Assert.Equal(8, card.Data.GetProperty("version").GetInt32());
        Assert.Empty(drafts.Versions);
    }

    [Fact]
    public async Task Rejected_delivery_never_presents_an_unverified_quote()
    {
        var (state, draft, prior) = Ready();
        var drafts = new QuoteStub(draft, rejectDelivery: true);
        Assert.True(AssistantAddressContinuation.CanContinue(ContinueVi, state, draft, 8, prior, Now));
        var result = await new AssistantBookingFlowService(drafts).ContinueAddressAsync(draft, state, Guid.NewGuid(), 42, default);
        Assert.Equal("BOOKING_VALIDATION_REQUIRED", result.ReasonCode);
        Assert.Empty(result.Blocks);
        Assert.Empty(result.Actions);
        Assert.Equal([8], drafts.Versions);
    }

    [Theory]
    [InlineData("arbitrary text")]
    [InlineData("no previous card")]
    [InlineData("malformed")]
    [InlineData("wrong field")]
    [InlineData("wrong draft")]
    [InlineData("different version")]
    [InlineData("stale card")]
    [InlineData("expired")]
    [InlineData("already quoted")]
    [InlineData("already booked")]
    [InlineData("blocked field")]
    [InlineData("pending topic")]
    [InlineData("unconfirmed evidence")]
    [InlineData("model evidence")]
    [InlineData("missing pickup proof")]
    [InlineData("stale coordinates")]
    [InlineData("invalid coordinates")]
    [InlineData("wrong selection")]
    [InlineData("different dates")]
    [InlineData("unconfirmed date")]
    [InlineData("past pickup")]
    public void Text_alone_or_a_stale_card_does_not_bypass_the_planner(string scenario)
    {
        var (state, draft, prior) = Ready();
        var trip = state.BookingProgress!;
        var text = ContinueVi;
        var now = Now;
        var version = draft.Version;
        switch (scenario)
        {
            case "arbitrary text": text += ", đổi xe"; break;
            case "no previous card": prior = prior with { Blocks = [] }; break;
            case "malformed": prior = prior with { Blocks = [new("addressCard", JsonSerializer.SerializeToElement(new { draftId = 1 }))] }; break;
            case "wrong field": prior = Previous(draft, state, "return"); break;
            case "wrong draft": draft = draft with { DraftId = Guid.NewGuid() }; break;
            case "different version": version++; break;
            case "stale card": draft = draft with { Version = ++version }; break;
            case "expired": draft = draft with { ExpiresAt = Now }; break;
            case "already quoted": draft = draft with { Status = "AwaitingConfirm", ConfirmToken = "test" }; break;
            case "already booked": draft = draft with { BookingId = 12 }; break;
            case "blocked field": state.Memory.BlockedFields.Add(new("dates", "date", Guid.NewGuid())); break;
            case "pending topic": state.Memory.UnresolvedTopics.Add(new("foreign_documents", null, Guid.NewGuid())); break;
            case "unconfirmed evidence": trip.Evidence["pickupAddress"] = trip.Evidence["pickupAddress"] with { Confirmation = "Unconfirmed" }; break;
            case "model evidence": trip.Evidence["pickupAddress"] = trip.Evidence["pickupAddress"] with { Origin = "inferred" }; break;
            case "missing pickup proof": trip.Evidence.Remove("pickupMode"); break;
            case "stale coordinates": trip.PickupLongitude = 107m; break;
            case "invalid coordinates": trip.PickupLatitude = draft.Slots.PickupLatitude = 91m; break;
            case "wrong selection": state.SelectedVehicle = new(90, "VF3"); break;
            case "different dates": draft.Slots.EndAt = draft.Slots.EndAt!.Value.AddDays(1); break;
            case "unconfirmed date": state.SlotEvidence.Remove("startAt"); break;
            case "past pickup": now = draft.Slots.StartAt!.Value.UtcDateTime; break;
            default: throw new ArgumentOutOfRangeException(nameof(scenario));
        }
        Assert.False(AssistantAddressContinuation.CanContinue(text, state, draft, version, prior, now));
    }

    private static (ConversationState, DraftResponse, AssistantAnswer) Ready(string field = "pickup")
    {
        var slots = new DraftSlots { VehicleId = 12, PickupMode = "delivery", PickupAddress = "72 Núi Thành",
            PickupLatitude = 16.1m, PickupLongitude = 108m, StartAt = new DateTimeOffset(Now.Date.AddDays(1).AddHours(1)),
            EndAt = new DateTimeOffset(Now.Date.AddDays(2).AddHours(1)) };
        if (field == "return") { slots.ReturnAddress = "77 Núi Thành"; slots.ReturnLatitude = 16.2m; slots.ReturnLongitude = 108m; }
        var draft = new DraftResponse(Guid.NewGuid(), 8, "ReadyToQuote", slots, [], null, null, null, null, Now.AddDays(1));
        var state = new ConversationState { FocusVehicleId = 12, SelectedVehicle = new(12, "Fortuner") };
        state.ActiveFilters["startAt"] = slots.StartAt.Value.ToString("O");
        state.ActiveFilters["endAt"] = slots.EndAt.Value.ToString("O");
        var confirmed = new SlotEvidence("CustomerForm", "Confirmed", null, null, null, Now);
        state.SlotEvidence["startAt"] = state.SlotEvidence["endAt"] = confirmed with { Precision = "DateTime" };
        state.BookingProgress = AssistantRentalUnderstanding.Current(state);
        var trip = state.BookingProgress;
        trip.PickupMode = slots.PickupMode;
        trip.PickupAddress = slots.PickupAddress; trip.PickupLatitude = slots.PickupLatitude; trip.PickupLongitude = slots.PickupLongitude;
        trip.ReturnAddress = slots.ReturnAddress; trip.ReturnLatitude = slots.ReturnLatitude; trip.ReturnLongitude = slots.ReturnLongitude;
        trip.Evidence["pickupMode"] = trip.Evidence[field + "Address"] = confirmed;
        return (state, draft, Previous(draft, state, field));
    }

    private static AssistantAnswer Previous(DraftResponse draft, ConversationState state, string field) => new("Select an address", [], [], [])
    {
        SelectedVehicle = state.SelectedVehicle, ReasonCode = "BOOKING_LOCATION_REQUIRED",
        RentalPeriod = AssistantBookingContinuation.ProgressPeriod(state.BookingProgress!),
        Blocks = [new("addressCard", JsonSerializer.SerializeToElement(new { draft.DraftId, version = draft.Version - 1,
            draft.Slots.VehicleId, field, query = "Núi Thành" }, AgentJson.Options))]
    };

    private sealed class QuoteStub(DraftResponse draft, bool rejectDelivery = false) : IAssistantDraftService
    {
        public List<int> Versions { get; } = [];
        public Task<DraftResponse> PrepareAsync(Guid conversationId, long userId, int? version, CancellationToken ct, Guid? operationId = null)
        {
            Versions.Add(version!.Value);
            if (rejectDelivery) throw new ValidationException(["Chưa thể tính phí giao xe."]);
            return Task.FromResult(draft with { Status = "AwaitingConfirm", Version = draft.Version + 1, ConfirmToken = "test" });
        }
        public Task<DraftResponse?> GetAsync(Guid conversationId, long userId, CancellationToken ct) => throw new NotSupportedException();
        public Task<DraftResponse> PatchAsync(Guid conversationId, long userId, int? version, JsonElement patch,
            CancellationToken ct, Guid? operationId = null) => throw new NotSupportedException();
        public Task<ConfirmActionResponse> ConfirmAsync(string token, long userId, ConfirmActionRequest request,
            CancellationToken ct, Guid? operationId = null) => throw new NotSupportedException();
        public Task<object> PaymentLinkAsync(Guid conversationId, long userId, CancellationToken ct,
            Guid? operationId = null) => throw new NotSupportedException();
        public Task<object> PaymentStatusAsync(long bookingId, long userId, CancellationToken ct) => throw new NotSupportedException();
    }
}
