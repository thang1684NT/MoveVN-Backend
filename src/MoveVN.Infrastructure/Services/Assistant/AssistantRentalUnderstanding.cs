using System.Globalization;
using System.Text.Json;
using System.Text.Json.Nodes;
using MoveVN.Application.Modules.Assistant;

namespace MoveVN.Infrastructure.Services.Assistant;

/// <summary>
/// Accepts a sparse semantic proposal from the internal planner/NLU, not from tool arguments.
/// The model interprets language; this boundary validates types and latest-message provenance.
/// These are editable proposals. Only the booking service can validate/quote/confirm a booking.
/// </summary>
public static class AssistantRentalUnderstanding
{
    private static readonly string[] Fields = ["pickupDate", "returnDate", "pickupTime", "returnTime", "pickupMode", "pickupAddress", "returnAddress", "promoCode"];

    public static bool Apply(ConversationState state, JsonElement? proposal, string latest,
        Guid messageId, long sequence, DateTime acceptedAt)
    {
        if (proposal is null || proposal.Value.ValueKind is JsonValueKind.Null or JsonValueKind.Undefined) return false;
        if (proposal.Value.ValueKind != JsonValueKind.Object) throw new AssistantProviderException("AI_INVALID_RESPONSE");
        // Validate the whole response before changing state. An unrelated quote or malformed
        // timestamp never partially overwrites a previously accepted rental period.
        var updates = new Dictionary<string, (string? Value, string Evidence)>();
        foreach (var property in proposal.Value.EnumerateObject())
        {
            if (!Fields.Contains(property.Name) || property.Value.ValueKind == JsonValueKind.Null) continue;
            var slot = property.Value;
            if (slot.ValueKind != JsonValueKind.Object || !slot.TryGetProperty("value", out var value)
                || value.ValueKind is not (JsonValueKind.String or JsonValueKind.Null)
                || !slot.TryGetProperty("evidence", out var proof) || proof.ValueKind != JsonValueKind.String
                || proof.GetString() is not { Length: > 0 and <= 2000 } span
                || !latest.Normalize().Contains(span.Normalize(), StringComparison.Ordinal))
                throw new AssistantProviderException("AI_INVALID_RESPONSE");
            var text = value.ValueKind == JsonValueKind.Null ? null : value.GetString();
            var valid = text == null || (property.Name.EndsWith("Date", StringComparison.Ordinal)
                ? DateOnly.TryParseExact(text, "yyyy-MM-dd", CultureInfo.InvariantCulture, DateTimeStyles.None, out _)
                : property.Name.EndsWith("Time", StringComparison.Ordinal)
                    ? TimeOnly.TryParseExact(text, "HH:mm", CultureInfo.InvariantCulture, DateTimeStyles.None, out _)
                    : property.Name == "pickupMode" ? text is "self_pickup" or "delivery"
                    : !string.IsNullOrWhiteSpace(text) && text.Length <= (property.Name == "promoCode" ? 50 : 500));
            if (!valid) throw new AssistantProviderException("AI_INVALID_RESPONSE");
            updates[property.Name] = (text, span);
        }
        if (updates.Count == 0) return false;
        var progress = Current(state);
        foreach (var (field, update) in updates)
        {
            switch (field)
            {
                case "pickupDate": progress.PickupDate = update.Value; break;
                case "returnDate": progress.ReturnDate = update.Value; break;
                case "pickupTime": progress.PickupTime = update.Value; break;
                case "returnTime": progress.ReturnTime = update.Value; break;
                case "pickupMode":
                    if (progress.PickupMode != update.Value) { progress.PickupLatitude = null; progress.PickupLongitude = null; }
                    progress.PickupMode = update.Value; break;
                case "pickupAddress":
                    if (progress.PickupAddress != update.Value) { progress.PickupLatitude = null; progress.PickupLongitude = null; }
                    progress.PickupAddress = update.Value; break;
                case "returnAddress":
                    if (progress.ReturnAddress != update.Value) { progress.ReturnLatitude = null; progress.ReturnLongitude = null; }
                    progress.ReturnAddress = update.Value; break;
                case "promoCode": progress.PromoCode = update.Value; break;
            }
            progress.Evidence[field] = new("user_provided", "Confirmed", messageId, sequence,
                AssistantInputPolicy.Redact(update.Evidence), acceptedAt);
        }
        progress.ProposedReturnDate = null;
        progress.ProposedTime = null;
        progress.Issue = null;
        AssistantBookingContinuation.ValidateProgress(progress, acceptedAt);
        state.BookingProgress = progress;
        Synchronize(state, progress, true);
        Synchronize(state, progress, false);
        if (updates.Keys.Any(field => field.EndsWith("Date", StringComparison.Ordinal) || field.EndsWith("Time", StringComparison.Ordinal)))
            state.Memory.BlockedFields.RemoveAll(field => field.Field == "dates");
        state.Memory.PendingQuestion = null;
        return true;
    }

    public static AssistantBookingProgress Current(ConversationState state)
    {
        if (state.BookingProgress is { } saved) return saved;
        var progress = new AssistantBookingProgress { VehicleId = state.SelectedVehicle?.Id ?? state.FocusVehicleId ?? 0 };
        Seed("startAt", "pickupDate", "pickupTime", true);
        Seed("endAt", "returnDate", "returnTime", false);
        return progress;
        void Seed(string filter, string dateField, string timeField, bool pickup)
        {
            if (!DateTimeOffset.TryParse(state.ActiveFilters[filter]?.ToString(), CultureInfo.InvariantCulture, DateTimeStyles.None, out var parsed)) return;
            var local = parsed.ToOffset(TimeSpan.FromHours(7));
            var proof = state.SlotEvidence.GetValueOrDefault(filter);
            // Do not promote an old search assumption to a customer-supplied booking time.
            var time = proof is { Confirmation: "Confirmed", Precision: not "DateOnly", Origin: "user_provided" or "CustomerForm" }
                ? local.ToString("HH:mm", CultureInfo.InvariantCulture) : null;
            if (pickup) { progress.PickupDate = local.ToString("yyyy-MM-dd"); progress.PickupTime = time; }
            else { progress.ReturnDate = local.ToString("yyyy-MM-dd"); progress.ReturnTime = time; }
            if (proof != null) { progress.Evidence[dateField] = proof; if (time != null) progress.Evidence[timeField] = proof; }
        }
    }

    private static void Synchronize(ConversationState state, AssistantBookingProgress progress, bool pickup)
    {
        var key = pickup ? "startAt" : "endAt";
        var date = pickup ? progress.PickupDate : progress.ReturnDate;
        var time = pickup ? progress.PickupTime : progress.ReturnTime;
        if (date == null || progress.Issue != null)
        {
            state.ActiveFilters.Remove(key);
            state.SlotEvidence.Remove(key);
            return;
        }
        state.ActiveFilters[key] = date + "T" + (time ?? "08:00") + ":00+07:00";
        var dateProof = progress.Evidence.GetValueOrDefault(pickup ? "pickupDate" : "returnDate");
        var timeProof = progress.Evidence.GetValueOrDefault(pickup ? "pickupTime" : "returnTime");
        if (dateProof == null) return;
        var complete = time != null && timeProof is { Origin: "user_provided" or "CustomerForm", Confirmation: "Confirmed" };
        state.SlotEvidence[key] = dateProof with { Confirmation = complete ? "Confirmed" : "Unconfirmed", Precision = complete ? "DateTime" : "DateOnly" };
        state.InferredCandidates.Remove(key);
    }

    public static JsonElement FromNlu(JsonObject updates, JsonObject? evidence)
    {
        var result = new JsonObject();
        foreach (var (source, target) in new[] { ("start_date", "pickupDate"), ("end_date", "returnDate"),
            ("start_time", "pickupTime"), ("end_time", "returnTime"), ("delivery_requested", "pickupMode"),
            ("delivery_address", "pickupAddress"), ("return_delivery_address", "returnAddress"), ("promo_code", "promoCode") })
        {
            if (!updates.ContainsKey(source) || evidence?[source] is not JsonObject proof) continue;
            // Calendar arithmetic (relative days/duration) may be labelled inferred
            // by NLU. It is still a review proposal grounded in the user's quote.
            // An inferred clock or pickup mode never becomes a supplied slot.
            var origin = proof["origin"]?.ToString();
            if (origin != "user_provided" && !(origin == "inferred" && source is "start_date" or "end_date")) continue;
            var value = updates[source]?.DeepClone();
            if (source == "delivery_requested" && value != null)
                value = JsonValue.Create(value.GetValue<bool>() ? "delivery" : "self_pickup");
            result[target] = new JsonObject { ["value"] = value, ["evidence"] = proof["evidence_text"]?.DeepClone() };
        }
        return JsonSerializer.SerializeToElement(result);
    }

    public static JsonElement? DraftPatch(ConversationState state)
    {
        var progress = state.BookingProgress;
        if (progress is not { VehicleId: > 0, Issue: null, PickupMode: "self_pickup" or "delivery" }
            || state.FocusVehicleId != progress.VehicleId || state.Memory.BlockedFields.Count > 0
            || AssistantBookingContinuation.PendingField(progress) != "ready"
            || !progress.Evidence.ContainsKey("pickupMode")) return null;
        var period = AssistantBookingContinuation.ProgressPeriod(progress)!;
        foreach (var key in new[] { "startAt", "endAt" })
            if (!state.SlotEvidence.TryGetValue(key, out var proof) || proof is not { Origin: "user_provided" or "CustomerForm", Confirmation: "Confirmed", Precision: "DateTime" }
                || !DateTimeOffset.TryParse(state.ActiveFilters[key]?.ToString(), out var date)
                || !DateTimeOffset.TryParse(key == "startAt" ? period.StartAt : period.EndAt, out var requested) || date != requested) return null;
        return JsonSerializer.SerializeToElement(new { vehicleId = progress.VehicleId, startAt = period.StartAt,
            endAt = period.EndAt, pickupMode = progress.PickupMode, pickupAddress = progress.PickupAddress,
            pickupLatitude = progress.PickupLatitude, pickupLongitude = progress.PickupLongitude,
            returnAddress = progress.ReturnAddress, returnLatitude = progress.ReturnLatitude, returnLongitude = progress.ReturnLongitude,
            promoCode = progress.PromoCode });
    }

    public static void SynchronizeExistingDraft(DraftSlots slots, ConversationState state, Guid messageId)
    {
        if (state.BookingProgress is not { } progress || messageId == Guid.Empty
            || !progress.Evidence.Values.Any(proof => proof.SourceMessageId == messageId)) return;
        var period = AssistantBookingContinuation.ProgressPeriod(progress);
        slots.StartAt = Read("startAt", period?.StartAt);
        slots.EndAt = Read("endAt", period?.EndAt);
        if (progress.VehicleId > 0 && state.FocusVehicleId == progress.VehicleId) slots.VehicleId = progress.VehicleId;
        if (progress.Evidence.GetValueOrDefault("pickupMode")?.SourceMessageId == messageId) slots.PickupMode = progress.PickupMode;
        if (progress.Evidence.GetValueOrDefault("pickupAddress")?.SourceMessageId == messageId)
        { slots.PickupAddress = progress.PickupAddress; slots.PickupLatitude = null; slots.PickupLongitude = null; }
        if (progress.Evidence.GetValueOrDefault("returnAddress")?.SourceMessageId == messageId)
        { slots.ReturnAddress = progress.ReturnAddress; slots.ReturnLatitude = null; slots.ReturnLongitude = null; }
        if (progress.Evidence.GetValueOrDefault("promoCode")?.SourceMessageId == messageId) slots.PromoCode = progress.PromoCode;
        DateTimeOffset? Read(string key, string? value) => progress.Issue == null
            && state.SlotEvidence.GetValueOrDefault(key) is { Origin: "user_provided" or "CustomerForm", Confirmation: "Confirmed", Precision: "DateTime" }
            && value is { Length: > 10 } && DateTimeOffset.TryParse(value, out var date) ? date : null;
    }
}
