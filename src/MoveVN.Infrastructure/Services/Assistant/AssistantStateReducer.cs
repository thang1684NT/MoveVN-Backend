using System.Globalization;
using System.Text.Json;
using System.Text.Json.Nodes;
using System.Text.RegularExpressions;
using MoveVN.Application.Common.Exceptions;
using MoveVN.Application.Modules.Assistant;
using MoveVN.Application.Common.Helpers;

namespace MoveVN.Infrastructure.Services.Assistant;

/// <summary>Model patches are proposals. Only independently evidenced latest-turn changes become active filters.</summary>
public static class AssistantStateReducer
{
    private static readonly HashSet<string> allowed = ["keyword", "type", "province", "district", "priceFrom", "priceTo", "dailyPriceTo",
        "startAt", "endAt", "page", "seatsMin", "transmission", "fuelType", "bodyType", "sortBy", "brandId", "focusVehicleId"];
    private static readonly JsonElement searchProperties = ToolRegistry.Schemas("Customer").Single(schema => schema.Name == "vehicles.search").Parameters.GetProperty("properties");
    private static readonly Dictionary<string, string> legacyAliases = new() {
        ["startDate"] = "startAt", ["endDate"] = "endAt", ["seatCount"] = "seatsMin" };

    public static ConversationState Normalize(ConversationState state)
    {
        state.Memory ??= new();
        if (state.ReplyLocale is not ("vi" or "en")) state.ReplyLocale = "vi";
        // This migration changes representation only; it never upgrades provenance or confirmation.
        foreach (var (legacy, native) in legacyAliases)
        {
            var inherited = !state.ActiveFilters.ContainsKey(native) && state.ActiveFilters.ContainsKey(legacy);
            var sameValue = Text(state.ActiveFilters[native]) == Text(state.ActiveFilters[legacy]);
            if (inherited)
                state.ActiveFilters[native] = state.ActiveFilters[legacy]?.DeepClone();
            state.ActiveFilters.Remove(legacy);
            if ((inherited || sameValue) && !state.SlotEvidence.ContainsKey(native) && state.SlotEvidence.TryGetValue(legacy, out var proof)) state.SlotEvidence[native] = proof;
            state.SlotEvidence.Remove(legacy);
            if (!state.InferredCandidates.ContainsKey(native) && state.InferredCandidates.ContainsKey(legacy))
                state.InferredCandidates[native] = state.InferredCandidates[legacy]?.DeepClone();
            state.InferredCandidates.Remove(legacy);
        }
        foreach (var key in state.ActiveFilters.Select(item => item.Key).ToArray())
        {
            if (!allowed.Contains(key) || key == "focusVehicleId") { state.ActiveFilters.Remove(key); continue; }
            var value = state.ActiveFilters[key];
            if (value == null) { state.ActiveFilters.Remove(key); continue; }
            if (CategoryField(key) is { } category)
            {
                try { state.ActiveFilters[key] = VehicleSearchValues.Category(Text(value), category); }
                catch (ValidationException)
                {
                    state.InferredCandidates[key] = value.DeepClone();
                    state.ActiveFilters.Remove(key);
                    state.Memory.BlockedFields.RemoveAll(field => field.Field == key);
                    state.Memory.BlockedFields.Add(new(key, "filter_value", state.SlotEvidence.GetValueOrDefault(key)?.SourceMessageId ?? Guid.Empty));
                    continue;
                }
            }
            if (key is "seatsMin" or "page" or "brandId")
            {
                if (int.TryParse(Text(value), out var integer) && integer > 0) state.ActiveFilters[key] = integer;
                else { state.InferredCandidates[key] = value?.DeepClone(); state.ActiveFilters.Remove(key); }
            }
            if (state.ActiveFilters[key] is { } active)
            {
                try { ToolRegistry.Validate(JsonSerializer.SerializeToElement(active), searchProperties.GetProperty(key)); }
                catch (ValidationException) { state.InferredCandidates[key] = active.DeepClone(); state.ActiveFilters.Remove(key); }
            }
        }
        state.StateSchemaVersion = 3;
        return state;
    }

    private static JsonObject NativeObject(JsonObject source, bool evidence = false)
    {
        var result = source.DeepClone().AsObject();
        foreach (var (legacy, native) in legacyAliases)
        {
            if (!result.ContainsKey(native) && result.ContainsKey(legacy)) result[native] = result[legacy]?.DeepClone();
            result.Remove(legacy);
        }
        if (!evidence && result["seatsMin"] != null)
            try
            {
                var seats = VehicleSearchValues.Seats(Text(result["seatsMin"]));
                if (seats != null) result["seatsMin"] = int.Parse(seats.TrimStart('>', '='), CultureInfo.InvariantCulture);
            }
            catch (ValidationException) { /* Invalid explicit counts must be clarified, not silently widened. */ }
        if (!evidence)
            foreach (var key in result.Select(x => x.Key).ToArray())
                if (result[key] != null && CategoryField(key) is { } category)
                    try { result[key] = VehicleSearchValues.Category(Text(result[key]), category); }
                    catch (ValidationException) { /* Keep the proposal for explicit clarification below. */ }
        return result;
    }

    private static string? CategoryField(string key) => key switch { "type" => "type", "fuelType" => "fuel", "transmission" => "transmission", "bodyType" => "body", _ => null };

    public static ConversationState Apply(ConversationState state, JsonObject patch, string latest,
        Guid? messageId = null, long? turnSequence = null, JsonObject? evidence = null, DateTime? acceptedAt = null)
    {
        Normalize(state);
        patch = NativeObject(patch);
        if (evidence != null) evidence = NativeObject(evidence, evidence: true);
        var text = AssistantNaturalInput.Normalize(latest);
        var accepted = acceptedAt ?? AssistantTurnExecution.Current?.AcceptedAt ?? DateTime.UtcNow;
        var oldDates = new[] { "startAt", "endAt" }.ToDictionary(key => key, key => state.ActiveFilters[key]?.DeepClone());
        var oldDateEvidence = new[] { "startAt", "endAt" }.ToDictionary(key => key, key => state.SlotEvidence.GetValueOrDefault(key));
        var oldProvince = state.ActiveFilters.ContainsKey("province") ? Text(state.ActiveFilters["province"]) : null;
        var provinceChanged = false;
        var oldKeyword = Text(state.ActiveFilters["keyword"]);
        foreach (var (key, value) in patch)
        {
            if (!allowed.Contains(key)) continue;
            var proof = evidence?[key] as JsonObject;
            var origin = Text(proof?["origin"]);
            var span = Text(proof?["evidence_text"]) ?? Text(proof?["evidenceText"]);
            var validSpan = span == null || latest.Normalize().Contains(span.Normalize(), StringComparison.Ordinal);
            if (value != null && (CategoryField(key) != null || key == "seatsMin"))
            {
                try
                {
                    if (key == "seatsMin") VehicleSearchValues.Seats(Text(value));
                    else VehicleSearchValues.Category(Text(value), CategoryField(key)!);
                }
                catch (ValidationException)
                {
                    state.InferredCandidates[key] = value.DeepClone();
                    if (validSpan && origin is not ("assumed" or "legacy_unverified"))
                    {
                        state.Memory.BlockedFields.RemoveAll(field => field.Field == key);
                        state.Memory.BlockedFields.Add(new(key, "filter_value", messageId ?? Guid.Empty));
                    }
                    continue;
                }
            }
            var current = key == "focusVehicleId" ? JsonValue.Create(state.FocusVehicleId) : state.ActiveFilters[key];
            // Interpret dates once in planner/NLU. Tool arguments cannot reparse
            // or overwrite slots already evidenced in this customer turn.
            if (key is "startAt" or "endAt" && state.BookingProgress is { Evidence.Count: > 0 } rental
                && rental.Evidence.Values.Any(item => messageId.HasValue && item.SourceMessageId == messageId
                    || turnSequence is > 0 && item.SourceTurnSequence == turnSequence)) continue;
            if (key is "startAt" or "endAt" && state.SlotEvidence.TryGetValue(key, out var acceptedProof)
                && acceptedProof.Origin is "inferred" or "derived"
                && (messageId.HasValue && acceptedProof.SourceMessageId == messageId
                    || turnSequence is > 0 && acceptedProof.SourceTurnSequence == turnSequence))
                continue; // The same user's relative instruction is applied once across NLU/planner/agent passes.
            if (JsonNode.DeepEquals(current, value)
                && !(value != null && (key is "startAt" or "endAt")
                    && (ExplicitTime(text, Text(value)!) || ProvesValue(state, key, value, text, accepted, out _)))
                && !(value != null && key == "seatsMin" && ProvesValue(state, key, value, text, accepted, out _))) continue;
            if (value == null)
            {
                if (!validSpan || !ClearRequested(key, text, current)) continue;
                if (key == "focusVehicleId") state.FocusVehicleId = null;
                else state.ActiveFilters.Remove(key);
                state.InferredCandidates.Remove(key);
                state.Memory.BlockedFields.RemoveAll(field => field.Field == key && field.Reason == "filter_value");
                state.SlotEvidence[key] = new("user_provided", "Confirmed", messageId, turnSequence,
                    AssistantInputPolicy.Redact(span ?? latest), DateTime.UtcNow);
                continue;
            }
            var semanticReference = key == "focusVehicleId" && validSpan && !string.IsNullOrWhiteSpace(span)
                && origin == "user_provided" && long.TryParse(Text(value), out var reference)
                && (state.ShownVehicles.Any(vehicle => vehicle.Id == reference) || state.SelectedVehicle?.Id == reference);
            var derived = false;
            var verified = semanticReference || validSpan && origin is not ("assumed" or "legacy_unverified" or "user_confirmed")
                && ProvesValue(state, key, value, text, accepted, out derived);
            if (!verified)
            {
                state.InferredCandidates[key] = value.DeepClone();
                if (key is "fuelType" or "transmission" or "bodyType" && current != null && !JsonNode.DeepEquals(current, value)
                    && validSpan && origin is not ("assumed" or "legacy_unverified"))
                {
                    state.Memory.BlockedFields.RemoveAll(field => field.Field == key);
                    state.Memory.BlockedFields.Add(new(key, "filter_value", messageId ?? Guid.Empty));
                }
                continue;
            }
            if (key == "focusVehicleId") state.FocusVehicleId = long.Parse(Text(value)!, CultureInfo.InvariantCulture);
            else state.ActiveFilters[key] = value.DeepClone();
            if (key == "province") provinceChanged = oldProvince != null && !string.Equals(oldProvince, Text(value), StringComparison.Ordinal);
            state.Memory.BlockedFields.RemoveAll(field => field.Field == key && field.Reason == "filter_value");
            var precision = key == "seatsMin"
                ? (Regex.IsMatch(text, @"\b(?:it nhat|toi thieu|at least|minimum(?: of)?|tu)\s+(?:\d{1,2}|mot|hai|ba|bon|nam|sau|bay|tam|chin|muoi)\s*(?:cho|ghe|seats?|seaters?|nguoi|people)\b") ? "MinimumSeats" : "ExactSeats")
                : key is "startAt" or "endAt" && !ExplicitTime(text, Text(value)!) ? "DateOnly" : null;
            var confirmation = derived || precision == "DateOnly" ? "Unconfirmed" : "Confirmed";
            var verifiedOrigin = key == "type" ? "system_verified" : derived ? "inferred" : "user_provided";
            state.SlotEvidence[key] = new(verifiedOrigin, confirmation,
                messageId, turnSequence, AssistantInputPolicy.Redact(span ?? latest), DateTime.UtcNow, precision);
            state.InferredCandidates.Remove(key);
        }
        if (Compact(AssistantInputPolicy.Fold(oldKeyword ?? "")) != Compact(AssistantInputPolicy.Fold(Text(state.ActiveFilters["keyword"]) ?? "")))
        {
            state.ActiveFilters.Remove("page");
            state.SlotEvidence.Remove("page");
            state.InferredCandidates.Remove("page");
            // A follow-up can introduce a new model even when it also asks for more results.
            state.SearchQuery = null;
            state.SearchQueryMessageId = null;
        }
        // A budget stated for one market must not silently constrain a different
        // city the customer has just re-targeted.
        if (provinceChanged && !patch.Any(pair => pair.Key is "priceFrom" or "priceTo" or "dailyPriceTo" && pair.Value != null))
        {
            foreach (var priceKey in new[] { "priceFrom", "priceTo", "dailyPriceTo" })
            {
                state.ActiveFilters.Remove(priceKey);
                state.InferredCandidates.Remove(priceKey);
                state.SlotEvidence.Remove(priceKey);
                state.Memory.BlockedFields.RemoveAll(field => field.Field == priceKey);
            }
        }
        if (DateTimeOffset.TryParse(Text(state.ActiveFilters["startAt"]), out var start)
            && DateTimeOffset.TryParse(Text(state.ActiveFilters["endAt"]), out var end) && end <= start)
        {
            foreach (var key in new[] { "startAt", "endAt" })
            {
                if (patch[key] != null) state.InferredCandidates[key] = patch[key]!.DeepClone();
                if (oldDates[key] == null) state.ActiveFilters.Remove(key); else state.ActiveFilters[key] = oldDates[key];
                if (oldDateEvidence[key] is { } oldEvidence) state.SlotEvidence[key] = oldEvidence; else state.SlotEvidence.Remove(key);
            }
        }
        return Normalize(state);
    }

    private static bool ProvesValue(ConversationState state, string key, JsonNode value, string text, DateTime accepted, out bool derived)
    {
        derived = false;
        var raw = Text(value) ?? "";
        var folded = AssistantInputPolicy.Fold(raw);
        switch (key)
        {
            case "type": return raw == "Car" // The default browsing class needs no customer evidence.
                || raw == "Motorbike" && (PositiveMatch(text, VehicleSearchValues.EvidencePattern("type", raw))
                    || PositiveMatch(text, @"\b(?:xe so(?!\s+san)|xe ga|tay ga|xe tay ga|scooter|underbone|mo to|xe mo to)\b"));
            case "seatsMin":
                if (!int.TryParse(raw, out var seats) || seats is < 1 or > 50) return false;
                var spoken = seats switch { 1 => "mot", 2 => "hai", 3 => "ba", 4 => "bon|tu", 5 => "nam", 6 => "sau", 7 => "bay", 8 => "tam", 9 => "chin", 10 => "muoi", _ => "(?!)" };
                return PositiveMatch(text, $@"(?<!\w)(?:{seats}|{spoken})[\s-]*(?:cho\b|ghe\b|c\b|seats?\b|seaters?\b|nguoi\b|people\b|passengers?\b)");
            case "transmission":
                if (AssistantNaturalInput.RejectsTransmission(text, raw)) return false;
                if (raw.Contains(','))
                {
                    var alternatives = raw.Split(',');
                    if (alternatives.ToHashSet().SetEquals(new[] { "Automatic", "CVT", "DCT" })
                        && PositiveMatch(text, VehicleSearchValues.EvidencePattern("transmission", "Automatic", "at", "san"))) return true;
                    return alternatives.All(value => ProvesValue(state, key, JsonValue.Create(value)!, text, accepted, out _));
                }
                return PositiveMatch(text, VehicleSearchValues.EvidencePattern("transmission", raw, "at", "san"))
                    || folded == "automatic" && PositiveMatch(text, @"\b(?:transmission|hop so)\s+at\b");
            case "fuelType":
                if (raw.Contains(',')) return raw.Split(',').All(fuel => ProvesValue(state, key, JsonValue.Create(fuel)!, text, accepted, out _));
                return PositiveMatch(text, VehicleSearchValues.EvidencePattern("fuel", raw));
            case "bodyType": return raw.Contains(',')
                ? raw.Split(',').All(value => ProvesValue(state, key, JsonValue.Create(value)!, text, accepted, out _))
                : PositiveMatch(text, VehicleSearchValues.EvidencePattern("body", raw));
            case "province":
                folded = Regex.Replace(folded, @"^(?:thanh pho|tinh|tp[.]?)\s*", "", RegexOptions.None, TimeSpan.FromMilliseconds(50));
                return ContainsWords(text, folded) || folded == "ho chi minh" && Match(text, @"\b(?:hcm|hcmc|sai gon|saigon|tphcm)\b")
                    || folded == "ha noi" && Match(text, @"\b(?:hn|hanoi)\b") || folded == "da nang" && Match(text, @"\bdanang\b");
            case "keyword":
                var name = Compact(folded);
                if (raw.Length > 120 || name.Length < 2 || name is "xe" or "thuexe" or "timxe" or "oto" or "car") return false;
                return PositiveMatch(text, @"(?<!\w)" + string.Join(@"[\s.\-]*", name.ToCharArray()) + @"(?!\w)");
            case "district":
                return raw.Length is >= 2 and <= 120 && !new[] { "xe", "thue xe", "tim xe", "o to", "car" }.Contains(folded)
                    && Compact(text).Contains(Compact(folded), StringComparison.Ordinal);
            case "priceFrom": case "priceTo": case "dailyPriceTo":
                if (AssistantLanguage.HasForeignCurrency(text) || !decimal.TryParse(raw, NumberStyles.Number, CultureInfo.InvariantCulture, out var money) || money is < 0 or > 1_000_000_000 || !MentionsMoney(text, money)) return false;
                var daily = Match(text, @"(?:/\s*ngay|moi ngay|mot ngay|1 ngay|per day|/day|daily)");
                var trip = Match(text, @"\b(?:tong|ca chuyen|whole trip|total|for the trip)\b");
                var minimum = AssistantNaturalInput.MinimumBudget(text);
                return key == "priceFrom" ? minimum && !daily
                    : !minimum && (key == "dailyPriceTo" ? daily || !trip && (state.ActiveFilters["dailyPriceTo"] != null && state.ActiveFilters["priceTo"] == null || state.Memory.BlockedFields.Any(field => field.Field == key && field.Reason == "currency"))
                    : trip || !daily && (state.ActiveFilters["priceTo"] != null && state.ActiveFilters["dailyPriceTo"] == null || Match(text, @"\b(?:budget|ngan sach)\b") || state.Memory.BlockedFields.Any(field => field.Field == key && field.Reason == "currency")));
            case "startAt": case "endAt": return ProvesDate(state, key, raw, text, accepted, out derived);
            case "focusVehicleId":
                if (!long.TryParse(raw, out var id) || !state.ShownVehicles.Any(vehicle => vehicle.Id == id) && state.FocusVehicleId != id) return false;
                var ordinal = AssistantNaturalInput.Ordinal(text);
                return ordinal != 0 ? state.ShownVehicles.Any(vehicle => vehicle.Id == id && vehicle.Idx == ordinal)
                    : Match(text, $@"\b(?:id|ma xe)\s*{id}\b") || state.FocusVehicleId == id && Match(text, @"\b(?:xe do|xe nay|con do|chiec do|that car|this car|the same car)\b")
                        || state.ShownVehicles.Any(vehicle => vehicle.Id == id && vehicle.Name is { Length: > 2 } name && Compact(text).Contains(Compact(AssistantInputPolicy.Fold(name)), StringComparison.Ordinal));
            case "page":
                if (!int.TryParse(raw, out var page) || page < 1) return false;
                if (page == 1) { derived = true; return true; }
                var prior = int.TryParse(Text(state.ActiveFilters["page"]), out var number) ? number : 1;
                derived = true;
                return page == prior + 1 && Match(text, @"\b(?:xem them|tiep theo|next|more)\b");
            case "sortBy":
                return raw == "price_asc" && Match(text, @"\b(?:re nhat|re hon|gia thap|tang dan|cheapest|cheaper|lowest price)\b")
                    || raw == "price_desc" && Match(text, @"\b(?:dat nhat|gia cao|giam dan|expensive)\b");
            default: return false;
        }
    }

    private static bool ProvesDate(ConversationState state, string key, string raw, string text, DateTime accepted, out bool derived)
    {
        derived = false;
        if (!raw.Contains('T') || !DateTimeOffset.TryParse(raw, CultureInfo.InvariantCulture, DateTimeStyles.None, out var parsed)) return false;
        var local = parsed.ToOffset(TimeSpan.FromHours(7));
        var today = DateOnly.FromDateTime(DateTime.SpecifyKind(accepted, DateTimeKind.Utc).AddHours(7));
        var extension = Regex.Match(text, @"\b(?:(?:them|extend)(?:\s+(?:the\s+)?rental)?(?:\s+by)?\s+(\d{1,2})\s*(?:ngay|days?)|(\d{1,2})\s+more\s+days?)\b", RegexOptions.None, TimeSpan.FromMilliseconds(50));
        if (key == "endAt" && extension.Success && DateTimeOffset.TryParse(Text(state.ActiveFilters["endAt"]), out var previous))
        {
            derived = true;
            var days = int.Parse(extension.Groups[1].Success ? extension.Groups[1].Value : extension.Groups[2].Value, CultureInfo.InvariantCulture);
            return days > 0 && parsed == previous.AddDays(days);
        }
        var duration = Regex.Match(text, @"\b(?:for|trong)\s+(\d{1,2})\s*(?:days?|ngay)\b", RegexOptions.None, TimeSpan.FromMilliseconds(50));
        if (key == "endAt" && duration.Success && !Match(text, @"\b(?:tomorrow|mai)\b")
            && DateTimeOffset.TryParse(Text(state.ActiveFilters["startAt"]), out var knownStart))
        {
            derived = true;
            return parsed == knownStart.AddDays(int.Parse(duration.Groups[1].Value, CultureInfo.InvariantCulture));
        }
        var dates = AssistantNaturalInput.Dates(text, today, state.ReplyLocale, out var relative);
        derived = relative;
        var shorthand = Regex.Match(text, @"(?<!\d)(\d{1,2})\s*[-–]\s*(\d{1,2})/(\d{1,2})(?:/(\d{4}))?(?!\d)", RegexOptions.None, TimeSpan.FromMilliseconds(50));
        if (dates.Count == 0 && shorthand.Success && !AssistantNaturalInput.AmbiguousSlashes(text, state.ReplyLocale))
        {
            foreach (var day in new[] { shorthand.Groups[1].Value, shorthand.Groups[2].Value })
                if (TryDate(day, shorthand.Groups[3].Value, shorthand.Groups[4].Value, today, out var date)) dates.Add(date);
        }
        else if (dates.Count == 0 && !AssistantNaturalInput.AmbiguousSlashes(text, state.ReplyLocale)) foreach (Match match in Regex.Matches(text, @"(?<!\d)(\d{1,2})/(\d{1,2})(?:/(\d{4}))?(?!\d)", RegexOptions.None, TimeSpan.FromMilliseconds(50)))
            if (TryDate(match.Groups[1].Value, match.Groups[2].Value, match.Groups[3].Value, today, out var date)) dates.Add(date);
        var pickup = Match(text, @"\b(?:nhan|bat dau|pickup|pick up|start)\b");
        var returning = Match(text, @"\b(?:tra|ket thuc|return|end)\b");
        if (!pickup && !returning && state.Memory.PendingQuestion is { } pending)
        {
            var question = AssistantInputPolicy.Fold(pending);
            pickup = Match(question, @"\b(?:nhan|pickup|pick up|start)\b");
            returning = Match(question, @"\b(?:tra|return|end)\b");
        }
        if (dates.Count == 0 && ExplicitTime(text, raw)
            && DateTimeOffset.TryParse(Text(state.ActiveFilters[key]), out var existing)
            && DateOnly.FromDateTime(existing.ToOffset(TimeSpan.FromHours(7)).DateTime) == DateOnly.FromDateTime(local.DateTime)
            && (key == "startAt" && pickup && !returning || key == "endAt" && returning && !pickup)) return true;
        if (dates.Count == 0 && (Match(text, @"\bngay kia\b") || Match(text, @"\b(?:mai|tomorrow)\b")))
        {
            if (key == "endAt" && !returning || key == "startAt" && returning && !pickup) return false;
            if (state.ActiveFilters["startAt"] != null && state.ActiveFilters["endAt"] != null && !pickup && !returning) return false;
            dates.Add(today.AddDays(Match(text, @"\bngay kia\b") ? 2 : 1));
            derived = true;
        }
        if (dates.Count == 0) return false;
        if (dates.Count == 1)
        {
            if (key == "endAt" && !returning || key == "startAt" && returning && !pickup) return false;
            if (state.ActiveFilters["startAt"] != null && state.ActiveFilters["endAt"] != null && !pickup && !returning) return false;
        }
        var expected = key == "startAt" ? dates[0] : dates[^1];
        // 08:00 is only a catalogue-search assumption; provenance explicitly marks DateOnly.
        return DateOnly.FromDateTime(local.DateTime) == expected && (local.TimeOfDay == TimeSpan.FromHours(8) || ExplicitTime(text, raw));
    }

    private static bool TryDate(string day, string month, string year, DateOnly today, out DateOnly date)
    {
        date = default;
        if (!int.TryParse(day, out var d) || !int.TryParse(month, out var m)) return false;
        var y = int.TryParse(year, out var explicitYear) ? explicitYear : today.Year;
        if (y is < 1 or > 9999 || m is < 1 or > 12 || d < 1 || d > DateTime.DaysInMonth(y, m)) return false;
        date = new(y, m, d);
        if (year.Length == 0 && date < today) date = date.AddYears(1);
        return true;
    }

    private static bool ExplicitTime(string text, string raw)
    {
        if (!DateTimeOffset.TryParse(raw, out var parsed)) return false;
        var time = parsed.ToOffset(TimeSpan.FromHours(7));
        return Match(text, $@"(?<!\d)0?{time.Hour}\s*(?::\s*{time.Minute:00}\b|h(?:\s*{time.Minute:00})?\b|gio\b)")
            || AssistantNaturalInput.MentionsClock(text, time.Hour, time.Minute);
    }

    private static bool ClearRequested(string key, string text, JsonNode? current)
    {
        if (key == "transmission" && (AssistantNaturalInput.RejectsTransmission(text, Text(current))
            || Match(text, @"\b(?:any transmission|either transmission|hop so nao cung duoc|khong yeu cau hop so)\b"))) return true;
        var target = key switch { "priceFrom" or "priceTo" or "dailyPriceTo" => "gia|ngan sach|budget|price", "seatsMin" => "cho|seats?",
            "province" or "district" => "khu vuc|dia diem|tinh|thanh pho|location", "transmission" => "hop so|tu dong|so san|transmission",
            "fuelType" => "nhien lieu|dien|xang|dau|fuel", "bodyType" => "kieu dang|dang xe|body type|body style", "startAt" or "endAt" => "ngay|thoi gian|date",
            "keyword" => "tu khoa|hang xe|dong xe|keyword", "focusVehicleId" => "xe da chon|lua chon|selected", _ => null };
        return target != null && Match(text, $@"\b(?:bo|xoa|khong gioi han|khong can(?: loc)?|khong con|clear|remove|no limit on)\s+(?:(?:gioi han|dieu kien|rang buoc|loc|yeu cau|muc|ve|theo|so|the|a|limit|on|filter|for)\s+){{0,4}}(?:{target})\b");
    }

    private static bool MentionsMoney(string text, decimal value)
    {
        text = Regex.Replace(text, @"\b\d{1,3}(?:[.,]\d{3})+\b", match => match.Value.Replace(",", "").Replace(".", ""));
        foreach (Match match in Regex.Matches(text, @"(?<![\d/])(\d+(?:[.,]\d+)?)\s*(trieu|million|thousand|tr|cu|k|nghin|ngan|vnd|dong)?(?:\s*(\d{1,3}))?", RegexOptions.None, TimeSpan.FromMilliseconds(50)))
        {
            var prefix = text[Math.Max(0, match.Index - 40)..match.Index];
            if (Match(prefix, @"\b(?:not|khong|dung|am|negative)\s*$")) continue;
            var minus = Regex.Match(prefix, @"[-−]\s*$", RegexOptions.None, TimeSpan.FromMilliseconds(50));
            // Preserve range separators (500k - 1500k), but never drop a unary
            // minus and treat an impossible negative budget as positive evidence.
            if (minus.Success && !Match(prefix[..minus.Index], @"\d\s*(?:trieu|million|thousand|tr|cu|k|nghin|ngan|vnd|dong)?\s*$")) continue;
            var unit = match.Groups[2].Value;
            if (unit.Length == 0 && !Match(text, @"\b(?:gia|ngan sach|budget|vnd|dong)\b")) continue;
            if (!decimal.TryParse(match.Groups[1].Value.Replace(',', '.'), NumberStyles.Number, CultureInfo.InvariantCulture, out var number)) continue;
            var multiplier = unit is "trieu" or "tr" or "cu" or "million" ? 1000000 : unit is "k" or "nghin" or "ngan" or "thousand" ? 1000 : 1;
            if (number > 1_000_000_000m / multiplier) continue;
            number *= multiplier;
            if (unit is "trieu" or "tr" && match.Groups[3].Success)
                number += decimal.Parse("0." + match.Groups[3].Value, CultureInfo.InvariantCulture) * 1000000;
            if (number == value) return true;
        }
        return false;
    }

    private static bool PositiveMatch(string text, string pattern) => Regex.Matches(text, pattern, RegexOptions.None, TimeSpan.FromMilliseconds(50)).Cast<Match>()
        .Any(match => !Match(text[Math.Max(0, match.Index - 40)..match.Index], @"\b(?:khong|dung|not|no|never|without|dont|don't|do not)\s*(?:(?:can|chon|lay|xe|so|want|need|an|a|any|only)\s+)*$"));
    private static bool ContainsWords(string text, string value) => Match(text, @"\b" + Regex.Escape(value) + @"\b");
    private static string Compact(string text) => Regex.Replace(text, @"[^a-z0-9]", "", RegexOptions.None, TimeSpan.FromMilliseconds(50));
    private static bool Match(string text, string expression) => Regex.IsMatch(text, expression, RegexOptions.None, TimeSpan.FromMilliseconds(50));
    private static string? Text(JsonNode? node) => node is JsonValue scalar && scalar.TryGetValue<string>(out var value) ? value : node?.ToJsonString();
}
