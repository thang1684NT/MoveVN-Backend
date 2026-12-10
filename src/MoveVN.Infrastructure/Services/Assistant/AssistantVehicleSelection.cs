using System.Text.RegularExpressions;
using System.Text.Json;
using MoveVN.Application.Modules.Assistant;

namespace MoveVN.Infrastructure.Services.Assistant;

// The customer's selection is distinct from vehicles merely returned by tools.
public static class AssistantVehicleSelection
{
    public static bool IsClear(string content) => AssistantInputPolicy.Fold(content).Trim(' ', '.', '!', '?')
        is "bo chon xe" or "bo xe dang chon" or "clear selected vehicle";

    public static long? Resolve(ConversationState state, string content, AssistantVehicleContext? context)
    {
        if (context?.Source == "assistant_card") return context.VehicleId;
        var text = AssistantInputPolicy.Fold(content);
        var ordinal = AssistantNaturalInput.Ordinal(text);
        if (ordinal > 0) return state.ShownVehicles.SingleOrDefault(vehicle => vehicle.Idx == ordinal)?.Id;
        var named = state.ShownVehicles.Where(vehicle => vehicle.Name is { Length: > 0 } name
            && Regex.IsMatch(text, @"(?<!\w)" + Regex.Escape(AssistantInputPolicy.Fold(name)) + @"(?!\w)", RegexOptions.None, TimeSpan.FromMilliseconds(100)))
            .Select(vehicle => vehicle.Id).Distinct().ToList();
        var comparing = Regex.IsMatch(text, @"\b(?:so sanh|compare|comparison|versus|vs)\b", RegexOptions.None, TimeSpan.FromMilliseconds(100));
        if (named.Count == 1 && !comparing) return named[0];
        return state.SelectedVehicle?.Id ?? state.FocusVehicleId ?? (state.VehicleSelectionCleared ? null : context?.VehicleId);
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
        var explicitlyNamed = state.LastIntent is "VEHICLE_DETAIL" or "BOOKING_REQUEST"
            && text.Contains(AssistantInputPolicy.Fold(name), StringComparison.Ordinal)
            && !Regex.IsMatch(text, @"\b(?:so sanh|compare|comparison|versus|vs)\b", RegexOptions.None, TimeSpan.FromMilliseconds(100));
        if (state.SelectedVehicle?.Id == id || explicitlyNamed) Set(state, new(id, name));
        RestoreFocus(state);
    }
}
