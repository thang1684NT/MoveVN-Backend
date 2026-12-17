using System.Text.Json;
using MoveVN.Application.Modules.Assistant;

namespace MoveVN.Infrastructure.Services.Assistant;

/// <summary>Recognizes the existing address-card follow-up only after the form patch has been accepted.</summary>
internal static class AssistantAddressContinuation
{
    public static bool CanContinue(string content, ConversationState state, DraftResponse? draft,
        int? expectedVersion, AssistantAnswer? prior, DateTime nowUtc)
    {
        // The text is a routing hint. The previous server card, draft and form evidence must all agree.
        if (content is not ("Tiếp tục đặt xe với địa chỉ vừa xác nhận" or "Continue booking with the confirmed address")
            || prior is not { ReasonCode: "BOOKING_LOCATION_REQUIRED", Blocks: [{ Type: "addressCard" }] }
            || draft is not { Version: > 1, BookingId: null, ConfirmToken: null, Quote: null }
            || draft.DraftId == Guid.Empty || draft.Version != expectedVersion || draft.ExpiresAt <= nowUtc
            || state.ActiveBookingId != null || state.VehicleSelectionCleared || state.Memory.UnresolvedTopics.Count != 0
            || state.BookingProgress is not { VehicleId: > 0 } trip
            || state.SelectedVehicle?.Id != trip.VehicleId || prior.SelectedVehicle?.Id != trip.VehicleId
            || AssistantRentalUnderstanding.DraftPatch(state) is not { } proposal) return false;

        var data = prior.Blocks[0].Data;
        if (data.ValueKind != JsonValueKind.Object) return false;
        AddressCard? card;
        try { card = data.Deserialize<AddressCard>(AgentJson.Options); }
        catch (JsonException) { return false; }
        if (card is not { Field: "pickup" or "return" } || card.DraftId != draft.DraftId
            || card.Version != draft.Version - 1 || card.VehicleId != trip.VehicleId) return false;

        var slots = draft.Slots;
        if (slots.VehicleId != trip.VehicleId || slots.PickupMode != trip.PickupMode || slots.PromoCode != trip.PromoCode
            || slots.PickupAddress != trip.PickupAddress || slots.PickupLatitude != trip.PickupLatitude || slots.PickupLongitude != trip.PickupLongitude
            || slots.ReturnAddress != trip.ReturnAddress || slots.ReturnLatitude != trip.ReturnLatitude || slots.ReturnLongitude != trip.ReturnLongitude
            || prior.RentalPeriod != AssistantBookingContinuation.ProgressPeriod(trip)
            || !proposal.GetProperty("startAt").TryGetDateTimeOffset(out var start) || start != slots.StartAt || start.UtcDateTime <= nowUtc
            || !proposal.GetProperty("endAt").TryGetDateTimeOffset(out var end) || end != slots.EndAt || end <= start) return false;

        var pickup = card.Field == "pickup";
        if (trip.Evidence.GetValueOrDefault(pickup ? "pickupAddress" : "returnAddress") is not { Origin: "CustomerForm", Confirmation: "Confirmed" }
            || (pickup && trip.PickupMode != "delivery") || string.IsNullOrWhiteSpace(pickup ? slots.PickupAddress : slots.ReturnAddress)
            || (pickup ? slots.PickupLatitude : slots.ReturnLatitude) is not (>= -90 and <= 90)
            || (pickup ? slots.PickupLongitude : slots.ReturnLongitude) is not (>= -180 and <= 180)) return false;

        // A pickup can be followed by a second address card for the return location.
        return draft is { Status: "ReadyToQuote", Missing.Count: 0 }
            || pickup && draft is { Status: "Collecting", Missing: ["returnCoordinates"] }
            && !string.IsNullOrWhiteSpace(slots.ReturnAddress) && slots.ReturnLatitude == null && slots.ReturnLongitude == null;
    }

    private sealed record AddressCard(Guid DraftId, int Version, long VehicleId, string Field);
}
