using System.Globalization;
using System.Net;
using System.Net.Http.Json;
using System.Text.Json;
using System.Text.Json.Nodes;
using Microsoft.Extensions.Configuration;
using MoveVN.Application.Modules.Assistant;

namespace MoveVN.Infrastructure.Services.Assistant;

/// <summary>Internal semantic proposals. The reducer, never model confidence, grants active state changes.</summary>
public sealed class AssistantNluClient(IHttpClientFactory factory, IConfiguration configuration)
{
    public async Task<ConversationState> UnderstandAsync(ConversationState state, IReadOnlyList<AssistantHistoryItem> history, CancellationToken ct)
    {
        if (history.Count == 0 || history[^1].Role != "user") throw new AssistantProviderException("AI_INVALID_RESPONSE");
        AssistantStateReducer.Normalize(state);
        var latest = history[^1].Content;
        var turn = AssistantTurnExecution.Current;
        if (turn != null) turn.UnderstoodSearchMessageId = null;
        var acceptedAt = turn?.AcceptedAt ?? DateTime.UtcNow;
        var remainingMs = Math.Min(6000, turn?.ReasoningRemainingMs ?? 6000);
        if (remainingMs <= 0) throw new AssistantProviderException("AI_TIMEOUT");
        using var budget = CancellationTokenSource.CreateLinkedTokenSource(ct);
        budget.CancelAfter(remainingMs);
        var baseUrl = configuration["Assistant:BaseUrl"] ?? configuration["AI_SEARCH_BASE_URL"];
        var key = configuration["Assistant:ApiKey"] ?? configuration["AI_SEARCH_API_KEY"];
        if (!Uri.TryCreate(baseUrl, UriKind.Absolute, out var uri)
            || uri.Scheme != "https" && !(uri.Scheme == "http" && uri.IsLoopback) || string.IsNullOrWhiteSpace(key))
            throw new AssistantProviderException("AI_UNAVAILABLE");
        var payload = new {
            history = AssistantHistoryWindow.Compact(history).Select(item => new { role = item.Role, content = AssistantInputPolicy.Redact(item.Content),
                messageId = item.MessageId, receivedAt = item.ReceivedAt, references = item.References, rentalPeriod = item.RentalPeriod }),
            current_date = DateTime.SpecifyKind(acceptedAt, DateTimeKind.Utc).AddHours(7).ToString("yyyy-MM-dd", CultureInfo.InvariantCulture),
            replyLocale = AssistantLanguage.Current,
            memory = state.Memory,
            state = RentalState(state), shown_cars = state.ShownVehicles.Take(20).Select(item => new {
                car_id = item.Id, car_name = item.Name ?? "Displayed vehicle " + item.Idx, daily_price = decimal.ToInt32(item.PricePerDay) }),
            focus_car_id = state.FocusVehicleId
        };
        using var client = factory.CreateClient("Assistant");
        using var request = new HttpRequestMessage(HttpMethod.Post, new Uri(uri.ToString().TrimEnd('/') + "/assistant/understand")) {
            Content = JsonContent.Create(payload, options: AgentJson.Options) };
        request.Headers.Add("X-API-Key", key);
        var allocatedCalls = Math.Min(2, turn?.RemainingModelCalls ?? 2);
        if (allocatedCalls == 0) throw new AssistantProviderException("AI_CALL_BUDGET_EXCEEDED");
        request.Headers.Add("X-Assistant-Calls-Remaining", allocatedCalls.ToString(CultureInfo.InvariantCulture));
        request.Headers.Add("X-Assistant-Budget-Ms", remainingMs.ToString(CultureInfo.InvariantCulture));
        if (turn != null)
        {
            request.Headers.Add("X-Assistant-Request-Id", turn.MessageId.ToString("D"));
            request.Headers.Add("X-Assistant-Accepted-At", DateTime.SpecifyKind(turn.AcceptedAt, DateTimeKind.Utc)
                .ToString("O", CultureInfo.InvariantCulture));
        }
        var received = false;
        try
        {
            using var response = await client.SendAsync(request, HttpCompletionOption.ResponseHeadersRead, budget.Token);
            received = true;
            turn?.RecordUsage(response, allocatedCalls);
            await using var stream = await response.Content.ReadAsStreamAsync(budget.Token);
            using var buffer = new MemoryStream();
            var chunk = new byte[8192];
            int read;
            while ((read = await stream.ReadAsync(chunk, budget.Token)) > 0)
            {
                if (buffer.Length + read > 128 * 1024) throw new AssistantProviderException("AI_INVALID_RESPONSE");
                buffer.Write(chunk, 0, read);
            }
            if (!response.IsSuccessStatusCode)
            {
                var code = response.StatusCode switch {
                    HttpStatusCode.TooManyRequests => "AI_RATE_LIMITED", HttpStatusCode.GatewayTimeout => "AI_TIMEOUT",
                    HttpStatusCode.Unauthorized or HttpStatusCode.Forbidden => "AI_INVALID_KEY", _ => "AI_PROVIDER_ERROR" };
                // Preserve machine diagnostics from the bounded internal response;
                // provider prose and arbitrary codes must never reach the client.
                try
                {
                    using var error = JsonDocument.Parse(buffer.ToArray());
                    if (error.RootElement.ValueKind == JsonValueKind.Object
                        && error.RootElement.TryGetProperty("detail", out var detail) && detail.ValueKind == JsonValueKind.String
                        && detail.GetString() is string known
                        && new[] { "AI_UNAVAILABLE", "AI_INVALID_KEY", "AI_RATE_LIMITED", "AI_TIMEOUT", "AI_PROVIDER_ERROR",
                            "AI_INPUT_TOO_LARGE", "AI_INVALID_RESPONSE", "AI_REQUEST_REJECTED", "AI_TOOLS_UNSUPPORTED" }.Contains(known))
                        code = known;
                }
                catch (JsonException) { }
                throw new AssistantProviderException(code);
            }
            buffer.Position = 0;
            var result = (await JsonNode.ParseAsync(buffer, cancellationToken: budget.Token))?.AsObject()
                ?? throw new AssistantProviderException("AI_INVALID_RESPONSE");
            if (result["context_updates"] is not JsonObject updates) throw new AssistantProviderException("AI_INVALID_RESPONSE");
            var evidence = result["slot_evidence"] as JsonObject;
            var patch = new JsonObject();
            var mappedEvidence = new JsonObject();
            foreach (var (slot, value) in updates)
            {
                if (slot is "start_date" or "end_date" or "start_time" or "end_time" or "delivery_requested") continue;
                var mapped = Map(slot, latest, state);
                if (slot == "car_type" && Text(value) is string carType
                    && (carType.Equals("Car", StringComparison.OrdinalIgnoreCase) || carType.Equals("Motorbike", StringComparison.OrdinalIgnoreCase))) continue;
                if (mapped == null) continue; // Identity/contact and booking mutations are not filter state.
                JsonNode? converted = value?.DeepClone();
                if (value != null)
                {
                    if (slot == "seat_count")
                    {
                        if (!int.TryParse(Text(value), out var seats)) throw new AssistantProviderException("AI_INVALID_RESPONSE");
                        converted = JsonValue.Create(seats);
                    }
                    else if (slot == "transmission") converted = JsonValue.Create(Text(value) switch { "automatic" => "Automatic", "manual" => "Manual", _ => Text(value) });
                }
                patch[mapped] = converted;
                if (evidence?[slot] is JsonObject proof) mappedEvidence[mapped] = proof.DeepClone();
            }
            // A full vehicle name takes precedence over auxiliary brand/model fields, regardless of JSON order.
            var carName = Text(updates["car_name"]);
            var brand = Text(updates["brand"]);
            var model = Text(updates["model"]);
            var keyword = !string.IsNullOrWhiteSpace(carName) ? carName : !string.IsNullOrWhiteSpace(brand) && !string.IsNullOrWhiteSpace(model)
                ? brand + " " + model : model ?? brand;
            if (!string.IsNullOrWhiteSpace(keyword))
            {
                patch["keyword"] = keyword;
                var proofKey = !string.IsNullOrWhiteSpace(carName) ? "car_name" : !string.IsNullOrWhiteSpace(model) ? "model" : "brand";
                if (evidence?[proofKey] is JsonObject proof) mappedEvidence["keyword"] = proof.DeepClone();
            }
            // Sparse absent fields retain their values and provenance. No summary or model ID grants authority.
            var messageId = turn?.MessageId ?? history[^1].MessageId;
            AssistantStateReducer.Apply(state, patch, latest, messageId, turn?.TurnSequence, mappedEvidence, acceptedAt);
            var action = Text(result["action"]);
            if (action is "GET_CAR_DETAILS" or "CREATE_BOOKING" or "CHECK_AVAILABILITY" or "CALCULATE_PRICE"
                && (state.SelectedVehicle == null || action == "CREATE_BOOKING")
                && state.FocusVehicleId is { } focused && state.ShownVehicles.FirstOrDefault(vehicle => vehicle.Id == focused) is { Name: { Length: > 0 } name }
                && messageId.HasValue && state.SlotEvidence.GetValueOrDefault("focusVehicleId")?.SourceMessageId == messageId)
                AssistantVehicleSelection.Set(state, new(focused, name));
            var rentalChanged = action is not ("GET_BOOKING" or "UPDATE_BOOKING" or "CANCEL_BOOKING")
                && AssistantRentalUnderstanding.Apply(state, AssistantRentalUnderstanding.FromNlu(updates, evidence), latest,
                messageId ?? Guid.Empty, turn?.TurnSequence ?? 0, acceptedAt);
            if (turn != null) turn.BookingRequested = action == "CREATE_BOOKING"
                || action != "SEARCH_CARS" && rentalChanged && (action == "NO_TOOL_REQUIRED"
                    || updates.ContainsKey("delivery_address") || updates.ContainsKey("delivery_requested") || updates.ContainsKey("promo_code"));
            var intent = Text(result["intent"]);
            if (intent is { Length: > 0 and <= 80 } && intent.All(character => char.IsAsciiLetterUpper(character) || character is '_' || char.IsDigit(character)))
                state.LastIntent = rentalChanged && action == "NO_TOOL_REQUIRED" ? "BOOKING_REQUEST" : intent;
            AssistantReadPlan.Observe(turn, history, result);
            return state;
        }
        catch (OperationCanceledException) when (!ct.IsCancellationRequested) { throw new AssistantProviderException("AI_TIMEOUT"); }
        catch (HttpRequestException) { throw new AssistantProviderException("AI_PROVIDER_ERROR"); }
        catch (Exception ex) when (ex is JsonException or InvalidOperationException or FormatException or OverflowException)
        { throw new AssistantProviderException("AI_INVALID_RESPONSE"); }
        finally
        {
            // A timed-out/lost HTTP response may have consumed tokens at the provider.
            if (!received) { turn?.RecordUsage(0, false); turn?.RecordUnknownCalls(allocatedCalls); }
        }
    }

    private static JsonObject RentalState(ConversationState state)
    {
        var filters = state.ActiveFilters;
        var result = new JsonObject();
        foreach (var (filter, slot) in new Dictionary<string, string> {
            ["province"] = "pickup_location", ["keyword"] = "car_name", ["fuelType"] = "fuel_type", ["bodyType"] = "car_type",
            ["priceFrom"] = "min_price", ["dailyPriceTo"] = "max_price", ["priceTo"] = "budget" })
            if (filters[filter] != null)
            {
                // Monetary filters can be stored as decimal JSON (1500000.0).
                // Python's strict Money contract expects an integer token.
                if (slot is "min_price" or "max_price" or "budget"
                    && decimal.TryParse(Text(filters[filter]), NumberStyles.Number, CultureInfo.InvariantCulture, out var money)
                    && money is >= 0 and <= 1_000_000_000 && decimal.Truncate(money) == money)
                    result[slot] = decimal.ToInt32(money);
                else result[slot] = filters[filter]!.DeepClone();
            }
        if (int.TryParse(Text(filters["seatsMin"]), out var seats)) result["seat_count"] = seats;
        if (Text(filters["transmission"]) is string transmission) result["transmission"] = transmission.ToLowerInvariant() switch {
            "automatic" or "at" => "automatic", "manual" or "mt" => "manual", _ => null };
        if (state.FocusVehicleId.HasValue) result["car_id"] = state.FocusVehicleId.Value;
        if (state.ActiveBookingId.HasValue) result["booking_id"] = state.ActiveBookingId.Value;
        foreach (var (filter, dateSlot, timeSlot) in new[] { ("startAt", "start_date", "start_time"), ("endAt", "end_date", "end_time") })
            if (DateTimeOffset.TryParse(Text(filters[filter]), out var date))
            {
                date = date.ToOffset(TimeSpan.FromHours(7));
                result[dateSlot] = date.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture);
                // A browsing default must never become a confirmed booking time merely through persistence.
                if (state.SlotEvidence.TryGetValue(filter, out var proof) && proof.Confirmation == "Confirmed" && proof.Precision != "DateOnly")
                    result[timeSlot] = date.ToString("HH:mm", CultureInfo.InvariantCulture);
            }
        var progress = AssistantRentalUnderstanding.Current(state);
        if (progress.PickupDate != null) result["start_date"] = progress.PickupDate;
        if (progress.ReturnDate != null) result["end_date"] = progress.ReturnDate;
        if (progress.PickupTime != null) result["start_time"] = progress.PickupTime;
        if (progress.ReturnTime != null) result["end_time"] = progress.ReturnTime;
        if (progress.PickupMode != null) result["delivery_requested"] = progress.PickupMode == "delivery";
        if (progress.PickupAddress != null) result["delivery_address"] = progress.PickupAddress;
        if (progress.ReturnAddress != null) result["return_delivery_address"] = progress.ReturnAddress;
        if (progress.PromoCode != null) result["promo_code"] = progress.PromoCode;
        return result;
    }

    private static string? Map(string slot, string latest, ConversationState state) => slot switch {
        "seat_count" => "seatsMin", "pickup_location" => "province", "transmission" => "transmission", "fuel_type" => "fuelType", "car_type" => "bodyType",
        "min_price" => "priceFrom", "car_id" => "focusVehicleId",
        "start_date" or "start_time" => "startAt", "end_date" or "end_time" => "endAt",
        "max_price" or "budget" => Daily(latest) ? "dailyPriceTo" : state.ActiveFilters["dailyPriceTo"] != null && state.ActiveFilters["priceTo"] == null
            && !AssistantInputPolicy.Fold(latest).Contains("tong") ? "dailyPriceTo" : "priceTo",
        _ => null
    };

    private static bool Daily(string latest)
    {
        var text = AssistantInputPolicy.Fold(latest);
        return text.Contains("/ngay") || text.Contains("moi ngay") || text.Contains("mot ngay") || text.Contains("per day") || text.Contains("/day") || text.Contains("daily");
    }

    private static string? Text(JsonNode? value) => value is JsonValue scalar && scalar.TryGetValue<string>(out var text) ? text : value?.ToJsonString();
}
