using System.Diagnostics;
using System.Text.Json;
using System.Text.Json.Nodes;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using MoveVN.Application.Modules.Assistant;
using MoveVN.Domain.Entities;
using MoveVN.Infrastructure.Persistence;

namespace MoveVN.Infrastructure.Services.Assistant;

public sealed class AgentOrchestrator(AppDbContext db, AssistantDocumentSession documents, IAssistantAgentClient ai, ConversationContextStore store,
    BookingDraftService drafts, IServiceScopeFactory scopes, IAssistantEvents? events = null,
    AssistantCapacityCoordinator? capacity = null) : IAgentOrchestrator
{
    public async Task<AssistantAnswer> RunAsync(Guid conversationId, Guid messageId, long userId,
        IReadOnlyList<AssistantHistoryItem> history, CancellationToken ct)
    {
        using var budget = CancellationTokenSource.CreateLinkedTokenSource(ct);
        var remaining = AssistantTurnExecution.Current?.RemainingMs ?? 60000;
        budget.CancelAfter(TimeSpan.FromMilliseconds(Math.Max(0, Math.Min(55000, remaining - 5000))));
        var token = budget.Token;
        var watch = Stopwatch.StartNew();
        var state = await store.LoadAsync(conversationId, userId, token);
        if (AssistantTurnExecution.Current is { } contextTurn) contextTurn.StateContext = state;
        var roles = await (from ur in db.UserRoles join r in db.Roles on ur.RoleId equals r.Id where ur.UserId == userId select r.Name).ToListAsync(token);
        var role = roles.Contains("Customer") ? "Customer" : roles.Contains("Owner") ? "Owner" : "Provider";
        var scratch = new List<AgentScratch>();
        var cache = new Dictionary<string, ToolEnvelope>();
        var browsing = false;
        JsonObject? hardConstraints = null;
        AgentStep? final = null;
        var finalUnavailable = false;
        AgentRepairFeedback? repairFeedback = null;
        var schemas = ToolRegistry.Schemas(role);
        if (state.BookingProgress is { PickupMode: "delivery" } delivery
            && (!delivery.PickupLatitude.HasValue || !delivery.PickupLongitude.HasValue))
            schemas = schemas.Where(schema => schema.Name is not ("booking.draft.prepare" or "pricing.quote" or "promotions.validate")).ToList();
        if (state.Memory.BlockedFields.Count > 0) schemas = schemas.Where(schema => !schema.Name.StartsWith("booking.", StringComparison.Ordinal)
            && schema.Name is not ("pricing.quote" or "promotions.validate" or "vehicles.availability")
            && !(schema.Name == "vehicles.search" && AssistantConversationObligations.SearchNeedsClarification(state))).ToList();
        var compactHistory = AssistantHistoryWindow.Compact(history, 7).Select(x => x with {
            Content = x.Role == "user" ? x.Content : x.Content[..Math.Min(x.Content.Length, 1200)] }).ToList();
        var reasoningSeconds = AssistantTurnExecution.Current is { } execution ? execution.ReasoningRemainingMs / 1000d
            : Math.Max(0, Math.Min(40, remaining / 1000d - 18));
        for (var iteration = 1; iteration <= 5 && watch.Elapsed.TotalSeconds < reasoningSeconds - 4; iteration++)
        {
            await PublishAsync("Thinking", token);
            AgentStep step;
            var prepared = iteration == 1 && AssistantCatalogReadResponse.IsSearchOnly(history[^1].Content)
                ? AssistantReadPlan.Prepare(AssistantTurnExecution.Current, state, schemas, conversationId, messageId, userId) : null;
            if (prepared != null) step = prepared;
            else using (var stepBudget = CancellationTokenSource.CreateLinkedTokenSource(token))
            {
                stepBudget.CancelAfter(TimeSpan.FromSeconds(Math.Min(15, Math.Max(0, reasoningSeconds - watch.Elapsed.TotalSeconds))));
                try { step = await AskAsync(iteration, false, stepBudget.Token); }
                catch (OperationCanceledException) when (!token.IsCancellationRequested) { break; }
                catch (AssistantProviderException ex) when (scratch.Count > 0
                    && ex.Code is not ("AI_STATE_SYNC_PENDING" or "AI_STALE_CONTEXT" or "AI_STALE_ATTEMPT")) { break; }
            }
            if (step.Type == "final") { final = step; break; }
            if (step.Type != "tool_calls" || step.Calls.Count is < 1 or > 6 || step.Calls.Select(x => x.Id).Distinct().Count() != step.Calls.Count)
                throw new AssistantProviderException("AI_INVALID_RESPONSE");
            if (AssistantTurnExecution.Current is { } turn && (step.Calls.Count > 1 || step.Calls.Any(x => ToolRegistry.IsMutation(x.Name))
                || scratch.Count > 0 && step.Calls.Any(x => scratch.All(s => s.Tool != x.Name)))) turn.WorkClass = "complex";
            // Read tools each have an independent scope/DbContext. Limit DB concurrency to two for the small pool.
            var concurrency = capacity?.DbReads ?? new SemaphoreSlim(2);
            var readCalls = step.Calls.Where(x => !ToolRegistry.IsMutation(x.Name))
                .GroupBy(x => x.Name == "vehicles.search" ? x.Name : x.Id).Select(x => x.First()).ToList();
            var search = readCalls.FirstOrDefault(x => x.Name == "vehicles.search");
            if (search != null && !browsing)
            {
                browsing = true;
                schemas = schemas.Where(tool => !AssistantVehicleSelection.RequiresChoiceAfterSearch(tool.Name)).ToList();
            }
            if (search != null && AssistantTurnExecution.Current is { } activeTurn)
            {
                activeTurn.BookingRequested = false;
                AssistantStateReducer.Apply(state, JsonNode.Parse(search.Args.GetRawText())!.AsObject(), activeTurn.LatestMessage,
                    activeTurn.MessageId, activeTurn.TurnSequence, acceptedAt: activeTurn.AcceptedAt);
                AssistantConversationObligations.ResolveEvidencedFields(state, activeTurn.MessageId);
                hardConstraints = AssistantConversationObligations.SearchFilters(state);
                // An absent type is not a request to change the customer's filters;
                // default to Car only when no vehicle class was evidenced this turn.
                hardConstraints["type"] ??= "Car";
            }
            var batches = await Task.WhenAll(readCalls.GroupBy(x => x.Name + Canonical(x.Args)).Select(async group => {
                await concurrency.WaitAsync(token);
                try { var entry = await ExecuteAsync(group.First(), iteration, token); return group.Select(call => entry with { CallId = call.Id }).ToList(); }
                finally { concurrency.Release(); }
            }));
            foreach (var entry in batches.SelectMany(x => x)) Fold(entry);
            // Persist reference state before draft validation; draft tools depend on preceding reads.
            await store.SaveAsync(conversationId, userId, state, token);
            if (prepared != null && step.Calls.Count == 1 && scratch.Count == 1 && scratch[0].Tool == "vehicles.search"
                && AssistantCatalogReadResponse.Content(scratch[0].Result, AssistantLanguage.Current) is { } catalogContent)
            {
                final = new() { Type = "final", Content = catalogContent, SuggestHandoff = !scratch[0].Result.Ok };
                break;
            }
            foreach (var call in step.Calls.Where(x => ToolRegistry.IsMutation(x.Name)))
            {
                var entry = await ExecuteAsync(call, iteration, token);
                Fold(entry);
                if (call.Name == "support.handoff" && entry.Result.Ok)
                    return new("Yêu cầu đã chuyển tới nhân viên. Bạn có thể tiếp tục nhắn tại đây.", [], [], []) {
                        Blocks = [new("handoffCard", entry.Result.Data)], QuickReplies = [] };
            }
        }
        if (final == null)
        {
            try
            {
                using var finalBudget = AssistantTurnExecution.Current?.Budget(token, 10, 8) ?? CancellationTokenSource.CreateLinkedTokenSource(token);
                final = await AskAsync(6, true, finalBudget.Token);
            }
            catch (Exception ex) when (ex is AssistantProviderException or OperationCanceledException && !ct.IsCancellationRequested)
            {
                finalUnavailable = true;
                final = new() { Type = "final", Content = "Mình chưa tra cứu xong. Bạn xem thông tin đã xác thực bên dưới hoặc nhờ nhân viên hỗ trợ nhé.", SuggestHandoff = true };
            }
        }
        if (final.Type != "final" || string.IsNullOrWhiteSpace(final.Content) || final.Content.Length > 8000 || final.Calls.Count != 0)
            throw new AssistantProviderException("AI_INVALID_RESPONSE");
        var facts = GroundingRenderer.Facts(scratch);
        using var verificationBudget = AssistantTurnExecution.Current?.Budget(ct, 3, 5) ?? CancellationTokenSource.CreateLinkedTokenSource(ct);
        var sources = await SourcesAsync(scratch, final.Sources, verificationBudget.Token);
        var policyContent = final.Content;
        var policyVerified = await AssistantEvidenceGuard.VerifyAsync(null, ai, policyContent, sources, verificationBudget.Token, sources.Count > 0);
        var rendered = GroundingRenderer.Render(final.Content, facts, policyVerified ? AssistantPolicySentences.NumericSentences(final.Content, sources) : null);
        if (rendered.Rejected && (AssistantTurnExecution.Current?.RemainingMs ?? 60000) > 10000)
        {
            repairFeedback = GroundingRenderer.RepairFeedback(final.Content, facts);
            try
            {
                using var repairBudget = AssistantTurnExecution.Current?.Budget(token, 5, 8) ?? CancellationTokenSource.CreateLinkedTokenSource(token);
                var retry = await AskAsync(6, true, repairBudget.Token);
                if (retry.Type == "final" && !string.IsNullOrWhiteSpace(retry.Content) && retry.Content.Length <= 8000
                    && retry.Calls.Count == 0 && retry.Sources != null && retry.Sources.Count <= 6)
                {
                    final = retry;
                    sources = await SourcesAsync(scratch, retry.Sources, repairBudget.Token);
                    policyContent = retry.Content;
                    policyVerified = await AssistantEvidenceGuard.VerifyAsync(null, ai, policyContent, sources, repairBudget.Token, sources.Count > 0);
                    rendered = GroundingRenderer.Render(retry.Content, facts, policyVerified ? AssistantPolicySentences.NumericSentences(retry.Content, sources) : null);
                }
            }
            catch (Exception ex) when (ex is AssistantProviderException or OperationCanceledException && !ct.IsCancellationRequested) { }
        }
        // Final verification uses caller cancellation so budget exhaustion can still save a truthful partial answer.
        var cards = scratch.Where(x => x.Result.Ok && (x.Tool.StartsWith("vehicles.") || x.Tool.StartsWith("bookings.") || x.Tool == "promotions.list"))
            .GroupBy(x => x.Tool).Select(x => x.Last()).Select(x => new AssistantToolResult(x.Tool, x.Result.Data)).ToList();
        var blocks = Blocks(scratch);
        var draft = browsing ? null : await drafts.GetAsync(conversationId, userId, ct);
        var quick = QuickReplies(draft, state);
        var disclosures = scratch.Where(x => x.Tool == "vehicles.search" && x.Result.Relaxations.Count > 0).LastOrDefault();
        var content = rendered.Content;
        if (disclosures != null)
            content += AssistantLanguage.Pick("\nMình đã mở rộng ", "\nI broadened the ") + string.Join(", ", disclosures.Result.Unmet.Select(x => x switch {
                "keyword" or "district" => AssistantLanguage.Pick("khu vực trong cùng tỉnh", "area within the same province"), "priceFrom" or "priceTo" or "dailyPriceTo" => AssistantLanguage.Pick("ngân sách", "budget"),
                "transmission" => AssistantLanguage.Pick("hộp số", "transmission"), "fuelType" => AssistantLanguage.Pick("nhiên liệu", "fuel type"), "brandId" => AssistantLanguage.Pick("hãng xe", "car brand"), _ => x }).Distinct()) + AssistantLanguage.Pick("; các xe gợi ý có thể khác điều kiện ban đầu.", "; these suggestions may differ from your original requirements.");
        if (scratch.Any(x => x.Result.Status is "error" or "empty") && cards.Count == 0 && blocks.Count == 0)
            content = scratch.Any(x => x.Result.Status == "error")
                ? "Phần tra cứu đang bị gián đoạn nên mình chưa thể kết luận kết quả. Bạn muốn thử lại hay gặp nhân viên hỗ trợ?"
                : "Mình chưa tìm thấy kết quả khớp các điều kiện này. Bạn muốn điều chỉnh yêu cầu hay gặp nhân viên hỗ trợ?";
        if (!policyVerified)
        {
            var partial = AssistantEvidenceGuard.VerifiedExcerpts(sources, cards);
            content = partial.Content;
            rendered.Rejected = true;
        }
        if (rendered.Rejected || scratch.Any(x => x.Result.Unmet.Count > 0))
            await MineAsync("unmet_or_grounding", ct);
        await store.SaveAsync(conversationId, userId, state, ct);
        await db.SaveChangesAsync(ct);
        if (state.LastIntent == "BOOKING_STATUS" && sources.Count == 0 && cards.Count == 1
            && scratch.All(entry => entry.Tool == "bookings.detail" && entry.Result.Ok)
            && AssistantBookingStatus.Render(cards[0], AssistantLanguage.Current) is { } bookingStatus)
            return bookingStatus with { Blocks = blocks };
        return AssistantBusinessNarrativeGuard.Apply(new(content, sources, cards, final.SuggestHandoff ? [new("RequestHandoff")] : []) {
            Blocks = blocks, QuickReplies = quick, PolicyVerified = true,
            ReasonCode = !policyVerified ? "POLICY_UNVERIFIED" : rendered.Rejected ? "UNGROUNDED_OUTPUT" : finalUnavailable ? "AI_FINAL_UNAVAILABLE"
                : scratch.Any(x => !x.Result.Ok) ? "TOOL_LOOKUP_FAILED" : scratch.Any(x => x.Result.Unmet.Count > 0) ? "SEARCH_RELAXED" : null,
            BusinessEvidence = scratch.Where(x => x.Result.Ok).Select(x => new AssistantToolResult(x.Tool, x.Result.Data)).ToList(),
            Outcome = rendered.Rejected || finalUnavailable || scratch.Any(x => !x.Result.Ok) ? "partial" : "answered" },
            scratch.Where(x => x.Result.Ok).Select(x => new AssistantToolResult(x.Tool, x.Result.Data)).ToList());

        async Task<AgentStep> AskAsync(int iteration, bool force, CancellationToken cancellation)
        {
            var draftContext = await drafts.GetAsync(conversationId, userId, cancellation);
            var start = Stopwatch.StartNew();
            var referenceTime = AssistantTurnExecution.Current?.AcceptedAt ?? DateTime.UtcNow;
            var response = await ai.StepAsync(new(new DateTimeOffset(DateTime.SpecifyKind(referenceTime, DateTimeKind.Utc)).ToOffset(TimeSpan.FromHours(7)).ToString("O"), role,
                new { state.ActiveFilters, state.SearchQuery, state.ShownVehicles, state.FocusVehicleId, state.SelectedVehicle, state.BookingProgress, state.ActiveBookingId, state.LastIntent, state.SlotEvidence, state.InferredCandidates, state.Memory, state.ReplyLocale, draft = draftContext },
                compactHistory, scratch, force ? [] : schemas, iteration, force, GroundingRenderer.Facts(scratch).Keys.Take(500).ToList()) {
                    ReplyLocale = AssistantLanguage.Current, RepairFeedback = repairFeedback }, cancellation);
            documents.Add(new AssistantTrace() { ConversationId = conversationId, MessageId = messageId, Step = iteration, Tool = "llm.step",
                Status = response.Type, LatencyMs = start.ElapsedMilliseconds, Model = response.Model, Tokens = response.Tokens,
                ReplyLocale = AssistantLanguage.Current, ContextLimited = compactHistory.Count < history.Count,
                ReasonCode = repairFeedback?.ReasonCode });
            await documents.SaveChangesAsync(cancellation);
            return response;
        }
        async Task<AgentScratch> ExecuteAsync(AgentCall call, int step, CancellationToken cancellation)
        {
            // Same-step calls are already in the model response when the schemas change.
            if (browsing && AssistantVehicleSelection.RequiresChoiceAfterSearch(call.Name))
                return new(call.Id, call.Name, call.Args, ToolEnvelope.Error("Ask the customer to choose a vehicle before changing or quoting a draft."));
            if (call.Name == "vehicles.search" && AssistantTurnExecution.Current != null)
            {
                var allowed = ToolRegistry.Schemas(role).Single(x => x.Name == "vehicles.search").Parameters.GetProperty("properties");
                var safe = new JsonObject(AssistantConversationObligations.SearchFilters(state).Where(x => allowed.TryGetProperty(x.Key, out _))
                    .Select(x => new KeyValuePair<string, JsonNode?>(x.Key, x.Value?.DeepClone())));
                call = call with { Args = JsonSerializer.SerializeToElement(safe, AgentJson.Options) };
            }
            if (call.Name == "vehicles.search" && hardConstraints != null && call.Args.ValueKind == JsonValueKind.Object)
            {
                var proposed = ToolRegistry.MergeFilters(AssistantConversationObligations.SearchFilters(state), JsonNode.Parse(call.Args.GetRawText())!.AsObject());
                if (new[] { "province", "type", "startAt", "endAt", "seatsMin" }.Any(key => proposed[key]?.ToJsonString() != hardConstraints[key]?.ToJsonString()))
                    return new(call.Id, call.Name, call.Args, ToolEnvelope.Error("Không được đổi tỉnh, ngày, loại xe hoặc số ghế trong lúc tự tìm lại. Hãy hỏi khách trước."));
            }
            var key = call.Name + ":" + Canonical(call.Args);
            ToolEnvelope? cached;
            lock (cache) cache.TryGetValue(key, out cached);
            if (cached != null) return new(call.Id, call.Name, call.Args, cached);
            await PublishAsync(call.Name, cancellation);
            var start = Stopwatch.StartNew();
            await using var scope = scopes.CreateAsyncScope();
            var registry = scope.ServiceProvider.GetRequiredService<ToolRegistry>();
            ToolEnvelope result;
            using (var toolBudget = AssistantTurnExecution.Current?.Budget(cancellation, 8, 18) ?? CancellationTokenSource.CreateLinkedTokenSource(cancellation))
            {
                try { result = await registry.ExecuteAsync(call, conversationId, userId, role, state, toolBudget.Token); }
                catch (OperationCanceledException) when (!cancellation.IsCancellationRequested)
                { result = ToolEnvelope.Error("AI_TOOL_TIMEOUT"); }
            }
            lock (cache) cache[key] = result;
            var traceDb = scope.ServiceProvider.GetRequiredService<AppDbContext>();
            // A failed transactional tool may leave tracked changes after rollback. Never flush them with its trace.
            traceDb.ChangeTracker.Clear();
            var traceDocuments = scope.ServiceProvider.GetRequiredService<AssistantDocumentSession>();
            traceDocuments.Add(new AssistantTrace() { ConversationId = conversationId, MessageId = messageId, Step = step, Tool = call.Name,
                ArgsJson = RedactedArgs(call.Args), Status = result.Status, LatencyMs = start.ElapsedMilliseconds,
                ReplyLocale = AssistantLanguage.Current, ReasonCode = result.Ok ? null : "TOOL_LOOKUP_FAILED",
                ResultSummary = JsonSerializer.Serialize(new { result.Status, unmet = result.Unmet, relaxationCount = result.Relaxations.Count }) });
            await traceDocuments.SaveChangesAsync(cancellation);
            return new(call.Id, call.Name, call.Args, result);
        }
        void Fold(AgentScratch entry)
        {
            scratch.Add(entry);
            if (!entry.Result.Ok) return;
            state.LastIntent = entry.Tool;
            if (entry.Tool == "vehicles.search")
            {
                // Keep CUSTOMER constraints, not the relaxed filter set, across turns.
                if (AssistantTurnExecution.Current == null)
                    state.ActiveFilters = ToolRegistry.MergeFilters(state.ActiveFilters, JsonNode.Parse(entry.Args.GetRawText())!.AsObject());
                hardConstraints ??= AssistantConversationObligations.SearchFilters(state);
                state.ShownVehicles = entry.Result.Data.GetProperty("items").EnumerateArray().Select((x, i) =>
                    new ShownVehicle(i + 1, x.GetProperty("id").GetInt64(), x.GetProperty("pricePerDay").GetDecimal(),
                        (x.TryGetProperty("brandName", out var brand) ? brand.GetString() : "") + " " + (x.TryGetProperty("modelName", out var model) ? model.GetString() : ""))).ToList();
            }
            if (entry.Tool == "vehicles.detail" && state.SelectedVehicle == null && entry.Result.Data.TryGetProperty("id", out var id)) state.FocusVehicleId = id.GetInt64();
        }
        Task PublishAsync(string status, CancellationToken cancellation) => events?.PublishAsync(userId, conversationId, status, cancellation) ?? Task.CompletedTask;
        async Task MineAsync(string reason, CancellationToken cancellation)
        {
            await new AssistantCaseMiner(documents).AddAsync(conversationId, messageId, reason, history.Last().Content, cancellation);
            await documents.SaveChangesAsync(cancellation);
        }
    }

    private async Task<List<AssistantSource>> SourcesAsync(List<AgentScratch> scratch, List<AssistantSourceReference> cited, CancellationToken ct)
    {
        var sources = scratch.Where(x => x.Tool == "policies.search" && x.Result.Ok).SelectMany(x =>
            x.Result.Data.GetProperty("sources").Deserialize<List<AssistantSource>>(AgentJson.Options) ?? []).DistinctBy(x => (x.Id, x.Version)).ToList();
        if (cited.Count > 6 || cited.Any(x => !sources.Any(s => s.Id == x.Id && s.Version == x.Version))) throw new AssistantProviderException("AI_INVALID_SOURCE");
        if (sources.Count > 0 && cited.Count == 0) throw new AssistantProviderException("AI_MISSING_SOURCES");
        var used = sources.Where(s => cited.Any(c => c.Id == s.Id && c.Version == s.Version)).ToList();
        if (used.Count == 0) return used;
        var ids = used.Select(source => source.Id).Distinct().ToList();
        var now = DateTime.UtcNow;
        var pages = await db.CmsPages.AsNoTracking().Where(x => ids.Contains(x.Id) && x.IsActive && x.Status == "PUBLISHED"
            && (x.EffectiveFromUtc == null || x.EffectiveFromUtc <= now)
            && (x.EffectiveToUtc == null || x.EffectiveToUtc > now))
            .Select(x => new { x.Id, x.Version, x.Content }).ToListAsync(ct);
        if (used.Any(source => !pages.Any(page => page.Id == source.Id && page.Version == source.Version
            && page.Content.Contains(source.Excerpt, StringComparison.Ordinal))))
            throw new AssistantProviderException("AI_INVALID_SOURCE");
        return used;
    }
    private static List<AssistantBlock> Blocks(List<AgentScratch> scratch)
    {
        var blocks = new List<AssistantBlock>();
        foreach (var entry in scratch.Where(x => x.Result.Ok).GroupBy(x => x.Tool).Select(x => x.Last()))
        {
            var type = entry.Tool switch {
                "vehicles.search" or "vehicles.compare" => "vehicleCards", "pricing.quote" or "promotions.validate" => "quoteCard",
                "booking.draft.prepare" or "booking.draft.update" => entry.Result.Data.TryGetProperty("confirmToken", out var t) && t.ValueKind == JsonValueKind.String ? "confirmCard" : "draftCard",
                "booking.cancel.propose" => "confirmCard", "bookings.detail" or "bookings.mine" => "bookingCard",
                "policies.search" => "policyCitation", "support.handoff" => "handoffCard", _ => null };
            if (type != null) blocks.Add(new(type, entry.Result.Data));
        }
        return blocks;
    }
    public static IReadOnlyList<string> QuickReplies(DraftResponse? draft, ConversationState state) => draft?.Missing.FirstOrDefault() switch {
        "startAt" or "endAt" => ["Cuối tuần này", "Ngày mai trong hai ngày"], "vehicleId" => ["Xem xe rẻ nhất", "Tìm xe khác"],
        "pickupMode" => ["Tôi tự đến nhận xe", "Tôi muốn giao xe"], "pickupAddress" => ["Tôi tự đến nhận xe", "Gặp nhân viên"],
        _ => state.ShownVehicles.Count > 0 ? ["Đặt xe đầu tiên", "Xem xe rẻ hơn", "So sánh các xe"] : ["Tìm xe thuê", "Xem đơn của tôi", "Gặp nhân viên"] };
    public static string Canonical(JsonElement args) => args.ValueKind switch {
        JsonValueKind.Object => "{" + string.Join(",", args.EnumerateObject().OrderBy(x => x.Name, StringComparer.Ordinal).Select(x => JsonSerializer.Serialize(x.Name) + ":" + Canonical(x.Value))) + "}",
        JsonValueKind.Array => "[" + string.Join(",", args.EnumerateArray().Select(Canonical)) + "]", _ => args.GetRawText() };
    private static string RedactedArgs(JsonElement args) => JsonSerializer.Serialize(args.EnumerateObject().ToDictionary(x => x.Name,
        x => "[redacted]"));
}
