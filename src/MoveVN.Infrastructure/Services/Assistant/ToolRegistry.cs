using System.Globalization;
using System.Text;
using System.Text.Json;
using System.Text.Json.Nodes;
using Microsoft.EntityFrameworkCore;
using MoveVN.Application.Common.Exceptions;
using MoveVN.Application.Modules.Assistant;
using MoveVN.Application.Modules.Bookings.Interfaces;
using MoveVN.Application.Modules.Vehicles.DTOs;
using MoveVN.Application.Modules.Vehicles.Interfaces;
using MoveVN.Infrastructure.Persistence;

using MoveVN.Application.Modules.Vehicles.Services;

namespace MoveVN.Infrastructure.Services.Assistant;

public sealed class ToolRegistry(AppDbContext db, IAssistantTools legacy, IPublicVehicleService vehicles,
    IBookingRepository bookings, BookingDraftService drafts, IAssistantRetrievalClient retrieval, IAssistantService assistant,
    IAssistantModelResolver? models = null)
{
    public static bool IsMutation(string name) => name.StartsWith("booking.", StringComparison.Ordinal) || name == "support.handoff";
    private static object Str(int max = 200) => new { type = new[] { "string", "null" }, maxLength = max };
    private static object Num(decimal max = 1_000_000_000) => new { type = new[] { "number", "null" }, minimum = 0, maximum = max };
    private static object Id() => new { type = "integer", minimum = 1 };
    private static object Date() => new { type = new[] { "string", "null" }, format = "date-time", maxLength = 40 };
    private static object Choice(params string[] values) => new { type = new[] { "string", "null" }, @enum = values.Cast<string?>().Append(null).ToArray() };
    private static Dictionary<string, object> VehicleArgs() => new() { ["vehicleId"] = Id(), ["vehicleIndex"] = Id() };
    private static Dictionary<string, object> DatesArgs()
    {
        var args = VehicleArgs(); args["startAt"] = Date(); args["endAt"] = Date(); return args;
    }
    private static Dictionary<string, object> SlotSchema() => new() { ["vehicleId"] = Id(), ["startAt"] = Date(), ["endAt"] = Date(),
        ["pickupMode"] = Choice("self_pickup", "delivery"), ["pickupAddress"] = Str(500), ["returnAddress"] = Str(500), ["promoCode"] = Str(50), ["customerNote"] = Str(500) };
    private static object ObjectSchema(Dictionary<string, object> properties, params string[] required) => new { type = "object", properties, required, additionalProperties = false };
    private static AgentToolSchema Schema(string name, string description, Dictionary<string, object> args, params string[] required) =>
        new(name, description, JsonSerializer.SerializeToElement(ObjectSchema(args, required), AgentJson.Options));
    public static IReadOnlyList<AgentToolSchema> Schemas(string role)
    {
        var result = new List<AgentToolSchema> {
            Schema("vehicles.search", "Find self-drive vehicles (Car or Motorbike). Args PATCH activeFilters. Hard: dates, province, type, seatsMin. Soft relaxation is automatic and disclosed. priceTo=trip total; dailyPriceTo=per day.", new() {
                ["keyword"] = Str(), ["district"] = Str(), ["province"] = Str(), ["type"] = Choice("Car", "Motorbike"),
                ["priceFrom"] = Num(), ["priceTo"] = Num(), ["dailyPriceTo"] = Num(), ["startAt"] = Date(), ["endAt"] = Date(),
                ["seatsMin"] = new { type = "integer", minimum = 1, maximum = 50 }, ["transmission"] = Str(), ["fuelType"] = Str(), ["bodyType"] = Str(), ["brandId"] = Id(),
                ["sortBy"] = Choice("price_asc", "price_desc"), ["page"] = new { type = "integer", minimum = 1, maximum = 1000 } }),
            Schema("vehicles.detail", "Public vehicle specification, optional dates check availability. Use vehicleIndex for shown order, omit ID for focus.", DatesArgs()),
            Schema("vehicles.availability", "Check dates without exposing other customers' bookings. Returns up to three available alternatives.", DatesArgs(), "startAt", "endAt"),
            Schema("vehicles.compare", "Compare up to three known vehicle IDs.", new() { ["ids"] = new { type = "array", items = Id(), minItems = 2, maxItems = 3, uniqueItems = true } }, "ids"),
            Schema("vehicles.reviews", "Public reviews only; no reviewer IDs.", VehicleArgs()),
            Schema("promotions.list", "Active promotions; eligibility still requires quote.", new()),
            Schema("pricing.quote", "Authoritative rental/discount/deposit/delivery breakdown. Reuses customer-selected pickup/return locations in the draft; delivery requires selecting an address suggestion. Never invent coordinates.", SlotSchema(), "vehicleId", "startAt", "endAt"),
            Schema("promotions.validate", "Validate promo on the actual dated rental subtotal.", SlotSchema(), "vehicleId", "startAt", "endAt", "promoCode"),
            Schema("fees.list", "Live published surcharge terms for a vehicle.", VehicleArgs()),
            Schema("locations.resolve", "Resolve text against active catalog areas; ambiguous results require customer choice. Never invent coordinates.", new() { ["text"] = Str(), ["province"] = Str() }, "text"),
            Schema("policies.search", "Verified active CMS policy excerpts with exact id/version citations.", new() { ["query"] = Str(2000) }, "query"),
            Schema("bookings.mine", "Authenticated user's bookings.", new() { ["page"] = Id() }),
            Schema("bookings.detail", "Authenticated user's booking.", new() { ["bookingId"] = Id() }, "bookingId"),
            Schema("bookings.cancellationQuote", "Read cancellation terms; does not cancel.", new() { ["bookingId"] = Id() }, "bookingId"),
            Schema("payments.status", "Check payment status for an owned booking; does not create payment.", new() { ["bookingId"] = Id() }, "bookingId")
        };
        if (role == "Customer") result.AddRange([
            Schema("booking.draft.update", "Update slots only. Never creates booking. Merge dates/vehicle from state explicitly; ask one missing slot.", new() { ["patch"] = ObjectSchema(SlotSchema()) }, "patch"),
            Schema("booking.draft.prepare", "Requote complete draft and issue customer confirmation card. Never creates booking.", new()),
            Schema("booking.draft.discard", "Discard an unbooked draft.", new()),
            Schema("booking.cancel.propose", "Propose cancellation of owned booking; customer must press confirm.", new() { ["bookingId"] = Id() }, "bookingId"),
            Schema("support.handoff", "Create support request for explicit staff requests or incidents/disputes. Transfers transcript to staff.", new() { ["reason"] = Str(500) }, "reason")
        ]);
        return result;
    }

    public async Task<ToolEnvelope> ExecuteAsync(AgentCall call, Guid conversationId, long userId, string role, ConversationState state, CancellationToken ct)
    {
        var result = await ExecuteCoreAsync(call, conversationId, userId, role, state, ct);
        return result.Hint == null ? result : result with { Hint = AssistantOutputLocalization.Text(result.Hint) };
    }
    private async Task<ToolEnvelope> ExecuteCoreAsync(AgentCall call, Guid conversationId, long userId, string role, ConversationState state, CancellationToken ct)
    {
        try
        {
            var schema = Schemas(role).SingleOrDefault(x => x.Name == call.Name);
            if (schema == null) return ToolEnvelope.Error("Tool không được phép.");
            if (state.Memory.BlockedFields.Count > 0 && (call.Name.StartsWith("booking.", StringComparison.Ordinal)
                || call.Name is "pricing.quote" or "promotions.validate" or "vehicles.availability"
                || call.Name == "vehicles.search" && AssistantConversationObligations.SearchNeedsClarification(state)))
                return ToolEnvelope.Error("CONTEXT_CLARIFICATION_REQUIRED");
            Validate(call.Args, schema.Parameters);
            var args = JsonNode.Parse(call.Args.GetRawText())!.AsObject();
            switch (call.Name)
            {
                case "vehicles.search": return await SearchAsync(AssistantConversationObligations.SearchFilters(state, MergeFilters(state.ActiveFilters, args)), ct,
                    exactSeats: state.SlotEvidence.GetValueOrDefault("seatsMin")?.Precision == "ExactSeats");
                case "vehicles.detail":
                case "vehicles.reviews":
                {
                    var id = VehicleId(args, state);
                    var card = await legacy.ExecuteAsync(userId, Legacy(call.Name, new { id }), ct);
                    if (call.Name == "vehicles.detail" && args["startAt"] != null && args["endAt"] != null)
                    {
                        var node = JsonNode.Parse(card.Data.GetRawText())!.AsObject();
                        var (start, end) = Dates(args);
                        node["available"] = !await bookings.HasOverlapAsync(id, start, end, null, ct);
                        node["availabilityChecked"] = true;
                        return ToolEnvelope.Success(node);
                    }
                    return ToolEnvelope.Success(card.Data);
                }
                case "vehicles.availability":
                {
                    var id = VehicleId(args, state);
                    var (start, end) = Dates(args);
                    var vehicle = await db.Vehicles.PublicListings().AsNoTracking().Include(x => x.Area).Include(x => x.Variant)
                        .SingleOrDefaultAsync(x => x.Id == id, ct) ?? throw new InvalidOperationException();
                    var available = !await bookings.HasOverlapAsync(id, start, end, null, ct);
                    var alternatives = new List<JsonElement>();
                    if (!available)
                    {
                        var altArgs = new JsonObject { ["province"] = vehicle.Area?.Province, ["type"] = vehicle.VehicleType,
                            ["startAt"] = start, ["endAt"] = end, ["seatsMin"] = vehicle.Variant?.SeatCount ?? 1 };
                        var search = await SearchAsync(altArgs, ct);
                        if (search.Data.TryGetProperty("items", out var items)) alternatives = items.EnumerateArray().Where(x => x.GetProperty("id").GetInt64() != id).Take(3).ToList();
                    }
                    return ToolEnvelope.Success(new { id, available, startAt = start, endAt = end, alternatives, conflict = available ? null : "unavailable" });
                }
                case "vehicles.compare":
                {
                    var items = new List<JsonElement>();
                    foreach (var id in args["ids"]!.AsArray().Select(x => x!.GetValue<long>()).Distinct())
                        items.Add((await legacy.ExecuteAsync(userId, Legacy("vehicles.detail", new { id }), ct)).Data);
                    return ToolEnvelope.Success(new { items, distanceAvailable = false });
                }
                case "pricing.quote":
                case "promotions.validate":
                    return ToolEnvelope.Success(await drafts.QuoteFromDraftAsync(conversationId, userId, JsonSerializer.SerializeToElement(args), ct));
                case "fees.list":
                {
                    var id = VehicleId(args, state);
                    if (!await db.Vehicles.PublicListings().AnyAsync(x => x.Id == id, ct)) return ToolEnvelope.Error("Không tìm thấy xe.");
                    var fees = await db.VehicleSurchargePolicies.AsNoTracking().Where(x => x.VehicleId == id && x.IsActive)
                        .Select(x => new { x.Id, x.FeeType, x.Name, x.Description, x.CalculationMethod, x.UnitPrice, x.IncludedKm,
                            x.AllowanceScope, x.LateGraceHours, x.LateDayThresholdHours, x.LateDailyRate, x.MaxAmount }).ToListAsync(ct);
                    return ToolEnvelope.Success(new { vehicleId = id, items = fees }, fees.Count == 0 ? "empty" : "ok");
                }
                case "locations.resolve": return await ResolveLocationAsync(args, ct);
                case "policies.search":
                {
                    var hits = await retrieval.RetrieveAsync(args["query"]!.GetValue<string>(), ct);
                    if (hits.Count > 6) throw new AssistantProviderException("AI_INVALID_SOURCE");
                    var ids = hits.Select(x => x.Id).ToList();
                    var candidates = await db.CmsPages.AsNoTracking().Where(x => x.IsActive && x.Status == "PUBLISHED").ToListAsync(ct);
                    var keys = candidates.Where(x => ids.Contains(x.Id) && !string.IsNullOrWhiteSpace(x.PolicyKey)).Select(x => x.PolicyKey).ToArray();
                    var pages = MoveVN.Application.Modules.CmsPages.Services.CmsPolicyResolver.Resolve(candidates.Where(x => ids.Contains(x.Id) || keys.Contains(x.PolicyKey)), DateTime.UtcNow)
                        .Where(x => ids.Contains(x.Id)).ToList();
                    var sources = new List<AssistantSource>();
                    foreach (var hit in hits)
                    {
                        var page = pages.SingleOrDefault(x => x.Id == hit.Id && x.Version == hit.Version);
                        if (page == null || string.IsNullOrWhiteSpace(hit.Excerpt) || !page.Content.Contains(hit.Excerpt, StringComparison.Ordinal))
                            throw new AssistantProviderException("AI_INVALID_SOURCE");
                        sources.Add(new(page.Id, page.Version, page.Title, page.Slug, hit.Excerpt) {
                            ContentType = page.ContentType, PolicyKey = page.PolicyKey, PolicyScope = page.PolicyScope, EffectiveFromUtc = page.EffectiveFromUtc,
                            EffectiveToUtc = page.EffectiveToUtc, SupersedesPageId = page.SupersedesPageId,
                            ContentHash = MoveVN.Application.Modules.CmsPages.Services.CmsPolicyResolver.ContentHash(page.Content),
                            ChunkId = hit.ChunkId, RetrievedAt = DateTime.UtcNow });
                    }
                    return ToolEnvelope.Success(new { sources }, sources.Count == 0 ? "empty" : "ok");
                }
                case "booking.draft.update":
                {
                    var patch = args["patch"]!.AsObject();
                    if (AssistantTurnExecution.Current != null && new[] { "startAt", "endAt" }.Any(key => patch[key] != null
                        && (!state.SlotEvidence.TryGetValue(key, out var evidence) || evidence.Confirmation != "Confirmed" || evidence.Precision == "DateOnly"
                            || evidence.Origin is "inferred" or "derived"
                            || !DateTimeOffset.TryParse(state.ActiveFilters[key]?.ToString(), out var known)
                            || !DateTimeOffset.TryParse(patch[key]?.ToString(), out var proposed) || known != proposed)))
                        return ToolEnvelope.Error("Cần khách xác nhận giờ nhận/trả xe; giờ mặc định tìm kiếm không phải giờ đặt xe.");
                    return ToolEnvelope.Success(await drafts.PatchAsync(conversationId, userId, await ExpectedDraftVersionAsync(call, ct),
                        JsonSerializer.SerializeToElement(patch), ct, OperationId(call)));
                }
                case "booking.draft.prepare": return ToolEnvelope.Success(await drafts.PrepareAsync(conversationId, userId, await ExpectedDraftVersionAsync(call, ct), ct, OperationId(call)));
                case "booking.draft.discard": return ToolEnvelope.Success(new { draft = await drafts.DiscardAsync(conversationId, userId, ct, OperationId(call)), discarded = true });
                case "booking.cancel.propose": return ToolEnvelope.Success(await drafts.ProposeCancellationAsync(conversationId, userId, args["bookingId"]!.GetValue<long>(), ct, OperationId(call)));
                case "payments.status": return ToolEnvelope.Success(await drafts.PaymentStatusAsync(args["bookingId"]!.GetValue<long>(), userId, ct));
                case "support.handoff":
                    if (AssistantTurnExecution.Current is { } turn && !new[] { "nhan vien", "gap nguoi", "staff", "human", "ho tro truc tiep" }
                        .Any(term => AssistantInputPolicy.Fold(turn.LatestMessage).Contains(term, StringComparison.Ordinal)))
                        return ToolEnvelope.Error("Cần khách đồng ý chuyển nhân viên. Hãy đề nghị chuyển và chờ khách xác nhận.");
                    return ToolEnvelope.Success(await assistant.HandoffAsync(conversationId, userId,
                        new(true, "Hỗ trợ từ trợ lý MoveVN", args["reason"]!.GetValue<string>()), ct));
                default:
                {
                    if (args.ContainsKey("bookingId")) { args["id"] = args["bookingId"]!.DeepClone(); args.Remove("bookingId"); }
                    var result = await legacy.ExecuteAsync(userId, new(call.Name, JsonSerializer.SerializeToElement(args)), ct);
                    return ToolEnvelope.Success(result.Data, result.Data.TryGetProperty("items", out var items) && items.GetArrayLength() == 0 ? "empty" : "ok");
                }
            }
        }
        catch (OperationCanceledException) when (ct.IsCancellationRequested) { throw; }
        catch (AssistantProviderException ex) when (ex.Code is "AI_INVALID_SOURCE" or "AI_POLICY_CONFLICT" or "AI_STATE_SYNC_PENDING" or "AI_STALE_ATTEMPT" or "AI_STALE_CONTEXT") { throw; }
        catch (ValidationException ex) { return ToolEnvelope.Error(string.Join("; ", ex.Errors).Substring(0, Math.Min(500, string.Join("; ", ex.Errors).Length))); }
        catch (AppException ex) { return ToolEnvelope.Error(ex.ErrorCode.Code); }
        catch (Exception) { return ToolEnvelope.Error("Chưa tra được hoặc tham số sai. Kiểm tra lại tham số; không suy đoán dữ liệu."); }
    }

    private static Guid? OperationId(AgentCall call)
    {
        var turn = AssistantTurnExecution.Current;
        return turn == null ? null : new Guid(System.Security.Cryptography.SHA256.HashData(System.Text.Encoding.UTF8.GetBytes($"{turn.MessageId:N}:{call.Name}:{AgentOrchestrator.Canonical(call.Args)}"))[..16]);
    }

    private async Task<int?> ExpectedDraftVersionAsync(AgentCall call, CancellationToken ct)
    {
        var operationId = OperationId(call);
        if (operationId == null) return null;
        var receipt = await db.AssistantOperationReceipts.AsNoTracking().SingleOrDefaultAsync(x => x.OperationId == operationId, ct);
        return receipt == null ? AssistantTurnExecution.Current?.DraftVersion : receipt.DraftVersion;
    }

    public static JsonObject MergeFilters(JsonObject previous, JsonObject patch)
    {
        var result = previous.DeepClone().AsObject();
        if (patch.ContainsKey("province") && patch["province"]?.ToJsonString() != previous["province"]?.ToJsonString())
            foreach (var key in new[] { "district", "keyword" }) result.Remove(key);
        foreach (var p in patch) { if (p.Value == null) result.Remove(p.Key); else result[p.Key] = p.Value.DeepClone(); }
        result["type"] ??= "Car";
        if (!patch.ContainsKey("page")) result["page"] = 1;
        return result;
    }

    private async Task<ToolEnvelope> SearchAsync(JsonObject requested, CancellationToken ct, bool exactSeats = false)
    {
        var applied = requested.DeepClone().AsObject();
        applied["type"] ??= "Car";
        if ((applied["startAt"] != null) != (applied["endAt"] != null)) return ToolEnvelope.Error("Cần cả ngày nhận và ngày trả.");
        if (applied["startAt"] != null) Dates(applied);
        if (Decimal(applied, "priceFrom") > Decimal(applied, "priceTo")) return ToolEnvelope.Error("Giá tối thiểu vượt giá tối đa.");
        var relaxations = new List<object>();
        var unmet = new List<string>();
        PublicVehicleAiSearchResponse result = null!;
        string? lastSearchFilters = null;
        for (var attempt = 0; attempt < 4; attempt++)
        {
            if (attempt == 1)
            {
                foreach (var key in new[] { "keyword", "district" })
                    if (applied[key] != null) { relaxations.Add(new { dropped = key, from = applied[key]!.DeepClone() }); unmet.Add(key); applied.Remove(key); }
            }
            if (attempt == 2)
            {
                foreach (var key in new[] { "priceFrom", "priceTo", "dailyPriceTo" })
                    if (Decimal(applied, key) is decimal value) {
                        var widened = Math.Round(value * (key == "priceFrom" ? 0.8m : 1.2m));
                        relaxations.Add(new { changed = key, from = value, to = widened }); unmet.Add(key); applied[key] = widened;
                    }
            }
            if (attempt == 3)
                foreach (var key in new[] { "transmission", "fuelType", "brandId" })
                    if (applied[key] != null) { relaxations.Add(new { dropped = key, from = applied[key]!.DeepClone() }); unmet.Add(key); applied.Remove(key); }
            // Some relaxation stages have no applicable fields. Do not repeat the
            // same embedding/database/ranking work when the search is unchanged.
            var searchFilters = applied.ToJsonString();
            if (searchFilters == lastSearchFilters) continue;
            lastSearchFilters = searchFilters;
            var start = DateValue(applied, "startAt"); var end = DateValue(applied, "endAt");
            var days = start.HasValue && end.HasValue ? Math.Max(1, (int)Math.Ceiling((end.Value - start.Value).TotalDays)) : 1;
            var dailyCap = Decimal(applied, "dailyPriceTo");
            var totalCap = Decimal(applied, "priceTo");
            if (dailyCap.HasValue) totalCap = totalCap.HasValue ? Math.Min(totalCap.Value, dailyCap.Value * days) : dailyCap * days;
            var keyword = Text(applied, "keyword") ?? "";
            var filters = new PublicVehicleAiSearchFilters {
                Type = Text(applied, "type"), Province = Text(applied, "province"), District = Text(applied, "district"),
                StartDate = start, EndDate = end, PriceFrom = Decimal(applied, "priceFrom"), PriceTo = totalCap,
                SeatCount = applied["seatsMin"] == null ? null : (exactSeats ? "" : ">=") + applied["seatsMin"], Transmission = Text(applied, "transmission"),
                FuelType = Text(applied, "fuelType"), BodyType = Text(applied, "bodyType"), BrandId = applied["brandId"]?.GetValue<int>() };
            var request = await AssistantSearchContext.RequestAsync(models, filters, keyword,
                applied["page"]?.GetValue<int>() ?? 1, Text(applied, "sortBy"), ct);
            result = await vehicles.SearchWithAiAsync(request, ct);
            if (filters.ModelId.HasValue || result.Result.Items.Count > 0) break;
        }
        var cards = new List<AssistantVehicleCard>();
        foreach (var v in result.Result.Items)
        {
            // Defense in depth: a parser/repository regression must not violate the minimum seats.
            // The list item already carries variant SeatCount/Transmission/FuelType, so no per-item
            // detail round-trips are needed here.
            if (requested["seatsMin"] != null && (v.SeatCount ?? 0) < requested["seatsMin"]!.GetValue<int>()) continue;
            cards.Add(new(v.Id, v.BrandName, v.ModelName, v.Year, v.VehicleType, v.PricePerDay, v.AreaName, v.FeaturedImage) {
                SeatCount = v.SeatCount, Transmission = v.Transmission, FuelType = v.FuelType,
                TotalDynamicPrice = DateValue(applied, "startAt").HasValue ? v.TotalDynamicPrice : null,
                RentalDays = DateValue(applied, "startAt").HasValue ? v.RentalDays : null });
        }
        var verified = result.AppliedFilters;
        var data = JsonSerializer.SerializeToElement(new { items = cards, result.Result.TotalCount, hasMore = result.Result.TotalCount > result.Result.Page * 5,
            page = result.Result.Page, lookupStatus = cards.Count == 0 ? "empty" : "success", availabilityChecked = applied["startAt"] != null,
            requestedFilters = requested, appliedFilters = new { verified.ModelId, verified.SeatCount, verified.FuelType,
                verified.FuelTypes, verified.Transmission, verified.Transmissions, verified.BodyType, verified.BodyTypes },
            nearMisses = cards.Count == 0 ? new[] { "Có thể hỏi khách đổi ngày hoặc tỉnh; chưa tự áp dụng." } : [] }, AgentJson.Options);
        return new(true, cards.Count == 0 ? "empty" : relaxations.Count > 0 ? "partial" : "ok", data, applied, relaxations, unmet,
            cards.Count == 0 ? "Không có xe thỏa điều kiện cứng. Hỏi khách đổi ngày/khu vực; không tự đổi." : relaxations.Count > 0 ? "Phải nói rõ các điều kiện đã nới." : null);
    }

    private async Task<ToolEnvelope> ResolveLocationAsync(JsonObject args, CancellationToken ct)
    {
        var text = Normalize(Text(args, "text") ?? "");
        var areas = await db.Area.AsNoTracking().Where(x => x.IsActive).ToListAsync(ct);
        var province = Normalize(Text(args, "province") ?? "");
        var landmarks = new Dictionary<string, string> { ["cau rong"] = "hai chau", ["my khe"] = "son tra", ["san bay da nang"] = "hai chau" };
        var target = landmarks.FirstOrDefault(x => text.Contains(x.Key, StringComparison.Ordinal)).Value ?? text;
        var matches = areas.Where(x => (province.Length == 0 || Normalize(x.Province).Contains(province, StringComparison.Ordinal))
            && (Normalize(x.District).Contains(target, StringComparison.Ordinal) || Normalize(x.Province).Contains(target, StringComparison.Ordinal)
                || text.Contains(Normalize(x.District), StringComparison.Ordinal))).Take(6)
            .Select(x => new { areaId = x.Id, x.Province, x.District, lat = (double?)null, lng = (double?)null }).ToList();
        return ToolEnvelope.Success(new { items = matches }, matches.Count == 0 ? "empty" : matches.Count > 1 ? "ambiguous" : "ok")
            with { Hint = matches.Count != 1 ? "Hỏi khách chọn tỉnh/quận cụ thể; chưa có tọa độ được xác thực." : null };
    }
    public static string Normalize(string text) => new(text.ToLowerInvariant().Replace('đ', 'd').Normalize(NormalizationForm.FormD)
        .Where(c => CharUnicodeInfo.GetUnicodeCategory(c) != UnicodeCategory.NonSpacingMark).ToArray());
    private static long VehicleId(JsonObject args, ConversationState state)
    {
        if (args["vehicleId"] != null) return args["vehicleId"]!.GetValue<long>();
        if (args["vehicleIndex"] != null) return state.ShownVehicles.Single(x => x.Idx == args["vehicleIndex"]!.GetValue<int>()).Id;
        return state.FocusVehicleId ?? throw new InvalidOperationException();
    }
    private static string? Text(JsonObject args, string key) => args[key]?.GetValue<string>();
    private static decimal? Decimal(JsonObject args, string key) => args[key]?.GetValue<decimal>();
    private static DateTime? DateValue(JsonObject args, string key) => args[key] == null ? null : DateTimeOffset.Parse(args[key]!.ToString(), CultureInfo.InvariantCulture).UtcDateTime;
    private static (DateTime Start, DateTime End) Dates(JsonObject args)
    {
        var start = DateValue(args, "startAt") ?? throw new InvalidOperationException();
        var end = DateValue(args, "endAt") ?? throw new InvalidOperationException();
        if (start < DateTime.UtcNow || end <= start) throw new ValidationException(["Ngày nhận phải ở tương lai; ngày trả sau ngày nhận."]);
        return (start, end);
    }
    private static AssistantToolCall Legacy(string name, object args) => new(name, JsonSerializer.SerializeToElement(args, AgentJson.Options));

    public static void Validate(JsonElement value, JsonElement schema)
    {
        var type = schema.GetProperty("type");
        var types = type.ValueKind == JsonValueKind.String ? new[] { type.GetString()! } : type.EnumerateArray().Select(x => x.GetString()!).ToArray();
        var actual = value.ValueKind switch { JsonValueKind.Object => "object", JsonValueKind.Array => "array", JsonValueKind.String => "string", JsonValueKind.Number => "number", JsonValueKind.Null => "null", _ => "boolean" };
        if (!types.Contains(actual) && !(actual == "number" && types.Contains("integer") && value.TryGetInt64(out _))) throw new ValidationException(["Sai kiểu tham số."]);
        if (value.ValueKind == JsonValueKind.Null) return;
        if (schema.TryGetProperty("enum", out var choices) && !choices.EnumerateArray().Any(x => x.GetRawText() == value.GetRawText())) throw new ValidationException(["Giá trị không được hỗ trợ."]);
        if (actual == "object")
        {
            var props = schema.GetProperty("properties");
            foreach (var required in schema.GetProperty("required").EnumerateArray())
                if (!value.TryGetProperty(required.GetString()!, out var v) || v.ValueKind == JsonValueKind.Null) throw new ValidationException(["Thiếu " + required.GetString()]);
            var seen = new HashSet<string>();
            foreach (var prop in value.EnumerateObject())
            {
                if (!seen.Add(prop.Name) || !props.TryGetProperty(prop.Name, out var child)) throw new ValidationException(["Tham số không được phép: " + prop.Name]);
                Validate(prop.Value, child);
            }
        }
        if (actual == "array")
        {
            if (value.GetArrayLength() < schema.GetProperty("minItems").GetInt32() || value.GetArrayLength() > schema.GetProperty("maxItems").GetInt32()) throw new ValidationException(["Số phần tử không hợp lệ."]);
            foreach (var item in value.EnumerateArray()) Validate(item, schema.GetProperty("items"));
            if (value.EnumerateArray().Select(x => x.GetRawText()).Distinct().Count() != value.GetArrayLength()) throw new ValidationException(["Không lặp phần tử."]);
        }
        if (actual == "string")
        {
            if (schema.TryGetProperty("maxLength", out var max) && value.GetString()!.Length > max.GetInt32()) throw new ValidationException(["Tham số quá dài."]);
            if (schema.TryGetProperty("format", out _) && (!value.TryGetDateTimeOffset(out _) || !System.Text.RegularExpressions.Regex.IsMatch(value.GetString()!, @"(Z|[+-]\d{2}:\d{2})$"))) throw new ValidationException(["Ngày cần ISO8601 kèm múi giờ."]);
        }
        if (actual == "number")
        {
            if (!value.TryGetDecimal(out var number) || schema.TryGetProperty("minimum", out var min) && number < min.GetDecimal()
                || schema.TryGetProperty("maximum", out var max) && number > max.GetDecimal()) throw new ValidationException(["Số ngoài giới hạn."]);
        }
    }
}
