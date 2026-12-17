using System.Text.Json;
using MoveVN.Application.Modules.Assistant;

namespace MoveVN.Infrastructure.Services.Assistant;

// Form replies use accepted customer slots and never assert a booking, price or availability.
internal static class AssistantRentalTurn
{
    public static bool TryPickupMode(ConversationState state, string latest, Guid messageId, long sequence, DateTime acceptedAt)
    {
        if (state.ActiveBookingId != null || state.SelectedVehicle is not { Id: > 0 } selected
            || state.BookingProgress is not { } progress || progress.VehicleId != selected.Id) return false;
        // These are the existing UI replies. Free text continues through semantic understanding.
        var mode = AssistantInputPolicy.Fold(latest).Trim().TrimEnd('.', '!') switch {
            "toi muon giao xe" or "i need delivery" or "i want delivery" => "delivery",
            "toi tu den nhan xe" or "i will collect it" or "i will pick up the car" => "self_pickup",
            _ => null
        };
        if (mode == null) return false;
        AssistantRentalUnderstanding.Apply(state, JsonSerializer.SerializeToElement(new {
            pickupMode = new { value = mode, evidence = latest } }), latest, messageId, sequence, acceptedAt);
        state.LastIntent = "BOOKING_REQUEST";
        return true;
    }

    public static bool CanRender(ConversationState state, Guid messageId) => state.ActiveBookingId == null
        && state.SelectedVehicle is { Id: > 0 } selected && state.BookingProgress is { } progress
        && progress.VehicleId == selected.Id && state.FocusVehicleId == selected.Id
        && progress.Evidence.Values.Any(proof => proof.SourceMessageId == messageId
            && proof.Confirmation == "Confirmed" && proof.Origin is "user_provided" or "CustomerForm");

    public static bool CanRender(ConversationState state, AssistantPlan plan, Guid messageId) => CanRender(state, messageId)
        && AssistantVehicleSelection.ShouldQuote(plan) && string.IsNullOrWhiteSpace(plan.PolicyQuery)
        && plan.Tools.All(tool => tool.Name == "vehicles.detail" && tool.Arguments.ValueKind == JsonValueKind.Object
            && tool.Arguments.TryGetProperty("id", out var id) && id.ValueKind == JsonValueKind.Number && id.TryGetInt64(out var value)
            && value == state.SelectedVehicle!.Id);
}
