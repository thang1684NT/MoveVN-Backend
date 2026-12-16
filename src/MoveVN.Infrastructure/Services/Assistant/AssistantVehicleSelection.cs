using System.Text.RegularExpressions;
using System.Text.Json;
using MoveVN.Application.Modules.Assistant;

namespace MoveVN.Infrastructure.Services.Assistant;

// The customer's selection is distinct from vehicles merely returned by tools.
public static class AssistantVehicleSelection
{
    // A search is still a choice between candidates, even when a draft already exists.
    public static bool ShouldQuote(AssistantPlan plan) => plan.Intent is ("BOOKING_REQUEST" or "CREATE_BOOKING")
        && !plan.Tools.Any(tool => tool.Name == "vehicles.search");

    internal static bool RequiresChoiceAfterSearch(string tool) => tool is "booking.draft.update" or "booking.draft.prepare"
        or "booking.draft.discard" or "pricing.quote" or "promotions.validate";

    public static bool IsClear(string content) => AssistantInputPolicy.Fold(content).Trim(' ', '.', '!', '?')
        is "bo chon xe" or "bo xe dang chon" or "clear selected vehicle";

    internal static void Clear(ConversationState state)
    {
        state.SelectedVehicle = null;
        state.FocusVehicleId = null;
        state.BookingProgress = null;
        state.VehicleSelectionCleared = true;
        state.LastIntent = null;
    }

    public static long? Resolve(ConversationState state, string content, AssistantVehicleContext? context)
    {
        if (context?.Source == "assistant_card") return context.VehicleId;
        var text = AssistantInputPolicy.Fold(content);
        var fallback = state.SelectedVehicle?.Id ?? state.FocusVehicleId ?? (state.VehicleSelectionCleared ? null : context?.VehicleId);
        if (Regex.IsMatch(text, @"\b(?:so sanh|compare|comparison|versus|vs|khong chon|khong lay|do not choose)\b", RegexOptions.None, TimeSpan.FromMilliseconds(100)))
            return fallback;
        var ordinal = AssistantNaturalInput.Ordinal(text);
        if (ordinal > 0) return state.ShownVehicles.SingleOrDefault(vehicle => vehicle.Idx == ordinal)?.Id;
        const string choice = @"\b(?:chon|lay|chot|doi sang|switch to|choose|select|pick)\s+(?:(?:xe|the)\s+)?";
        var named = state.ShownVehicles.Where(vehicle => vehicle.Name is { Length: > 0 } name
            && Regex.IsMatch(text, choice + Regex.Escape(AssistantInputPolicy.Fold(name)) + @"(?!\w)", RegexOptions.None, TimeSpan.FromMilliseconds(100)))
            .Select(vehicle => vehicle.Id).Distinct().ToList();
        return named.Count == 1 ? named[0] : fallback;
    }

    public static void Set(ConversationState state, AssistantSelectedVehicle vehicle)
    {
        if (state.SelectedVehicle?.Id != vehicle.Id && state.BookingProgress?.VehicleId != vehicle.Id)
        {
            // Rental dates belong to the trip. A different vehicle still needs a
            // fresh live quote; it does not erase customer-provided dates/times.
            if (state.BookingProgress is { Evidence.Count: > 0 } rental) rental.VehicleId = vehicle.Id;
            else state.BookingProgress = null;
        }
        state.SelectedVehicle = vehicle;
        state.VehicleSelectionCleared = false;
        state.FocusVehicleId = vehicle.Id;
    }

    public static void RestoreFocus(ConversationState state)
    {
        if (state.SelectedVehicle != null) state.FocusVehicleId = state.SelectedVehicle.Id;
    }

    public static void ObserveDetail(ConversationState state, JsonElement data, string content)
    {
        if (data.ValueKind != JsonValueKind.Object || !data.TryGetProperty("id", out var value) || !value.TryGetInt64(out var id)) return;
        string? Field(string key) => data.TryGetProperty(key, out var field) && field.ValueKind == JsonValueKind.String ? field.GetString() : null;
        var name = AssistantVehicleOverview.Name(Field("brandName"), Field("modelName"), null);
        if (name.Length == 0) return;
        var text = AssistantInputPolicy.Fold(content);
        var explicitlyNamed = state.SelectedVehicle == null && state.LastIntent is ("VEHICLE_DETAIL" or "BOOKING_REQUEST")
            && text.Contains(AssistantInputPolicy.Fold(name), StringComparison.Ordinal)
            && !Regex.IsMatch(text, @"\b(?:so sanh|compare|comparison|versus|vs)\b", RegexOptions.None, TimeSpan.FromMilliseconds(100));
        if (state.SelectedVehicle?.Id == id || explicitlyNamed) Set(state, new(id, name));
        RestoreFocus(state);
    }
}
