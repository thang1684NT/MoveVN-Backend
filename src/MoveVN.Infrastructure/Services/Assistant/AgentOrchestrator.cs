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
    BookingDraftService drafts, IServiceScopeFactory scopes, IAssistantEvents? events = null) : IAgentOrchestrator
{
    public async Task<AssistantAnswer> RunAsync(Guid conversationId, Guid messageId, long userId,
        IReadOnlyList<AssistantHistoryItem> history, CancellationToken ct)
    {
        using var budget = CancellationTokenSource.CreateLinkedTokenSource(ct);
        budget.CancelAfter(TimeSpan.FromSeconds(60));
        var token = budget.Token;
        var watch = Stopwatch.StartNew();
        var state = await store.LoadAsync(conversationId, userId, token);
        var roles = await (from ur in db.UserRoles join r in db.Roles on ur.RoleId equals r.Id where ur.UserId == userId select r.Name).ToListAsync(token);
        var role = roles.Contains("Customer") ? "Customer" : roles.Contains("Owner") ? "Owner" : "Provider";
        var scratch = new List<AgentScratch>();
        var cache = new Dictionary<string, ToolEnvelope>();
        JsonObject? hardConstraints = null;
        AgentStep? final = null;
        var schemas = ToolRegistry.Schemas(role);
        var compactHistory = history.TakeLast(5).Select(x => new AssistantHistoryItem(x.Role, x.Content[..Math.Min(x.Content.Length, x.Role == "user" ? 2000 : 400)])).ToList();
        for (var iteration = 1; iteration <= 5 && watch.Elapsed.TotalSeconds < 47; iteration++)
        {
            await PublishAsync("Thinking", token);
            AgentStep step;
            using (var stepBudget = CancellationTokenSource.CreateLinkedTokenSource(token))
            {
                stepBudget.CancelAfter(TimeSpan.FromSeconds(Math.Min(25, Math.Max(1, 48 - watch.Elapsed.TotalSeconds))));
                try { step = await AskAsync(iteration, false, stepBudget.Token); }
                catch (OperationCanceledException) when (!token.IsCancellationRequested) { break; }
            }
            if (step.Type == "final") { final = step; break; }
            if (step.Type != "tool_calls" || step.Calls.Count is < 1 or > 6 || step.Calls.Select(x => x.Id).Distinct().Count() != step.Calls.Count)
                throw new AssistantProviderException("AI_INVALID_RESPONSE");
            // Read tools each have an independent scope/DbContext. Limit DB concurrency to two for the small pool.
            using var concurrency = new SemaphoreSlim(2);
            var readCalls = step.Calls.Where(x => !ToolRegistry.IsMutation(x.Name)).ToList();
            var batches = await Task.WhenAll(readCalls.GroupBy(x => x.Name + Canonical(x.Args)).Select(async group => {
                await concurrency.WaitAsync(token);
                try { var entry = await ExecuteAsync(group.First(), iteration, token); return group.Select(call => entry with { CallId = call.Id }).ToList(); }
                finally { concurrency.Release(); }
            }));
            foreach (var entry in batches.SelectMany(x => x)) Fold(entry);
            // Persist reference state before draft validation; draft tools depend on preceding reads.
            await store.SaveAsync(conversationId, userId, state, token);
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
            try { final = await AskAsync(6, true, token); }
            catch (Exception ex) when (ex is AssistantProviderException or OperationCanceledException && !ct.IsCancellationRequested)
            {
                final = new() { Type = "final", Content = "Mình chưa tra cứu xong. Bạn xem thông tin đã xác thực bên dưới hoặc nhờ nhân viên hỗ trợ nhé.", SuggestHandoff = true };
            }
        }
        if (final.Type != "final" || string.IsNullOrWhiteSpace(final.Content) || final.Content.Length > 8000 || final.Calls.Count != 0)
            throw new AssistantProviderException("AI_INVALID_RESPONSE");
        var facts = GroundingRenderer.Facts(scratch);
        var rendered = GroundingRenderer.Render(final.Content, facts);
        if (rendered.Rejected && watch.Elapsed.TotalSeconds < 50)
        {
            try
            {
                var retry = await AskAsync(6, true, token);
                if (retry.Type == "final" && retry.Content != null) { final = retry; rendered = GroundingRenderer.Render(retry.Content, facts); }
            }
            catch (Exception ex) when (ex is AssistantProviderException or OperationCanceledException && !ct.IsCancellationRequested) { }
        }
        // Final verification uses caller cancellation so budget exhaustion can still save a truthful partial answer.
        var sources = await SourcesAsync(scratch, final.Sources, ct);
        var cards = scratch.Where(x => x.Result.Ok && (x.Tool.StartsWith("vehicles.") || x.Tool.StartsWith("bookings.") || x.Tool == "promotions.list"))
            .GroupBy(x => x.Tool).Select(x => x.Last()).Select(x => new AssistantToolResult(x.Tool, x.Result.Data)).ToList();
        var blocks = Blocks(scratch);
        var draft = await drafts.GetAsync(conversationId, userId, ct);
        var quick = QuickReplies(draft, state);
        var disclosures = scratch.Where(x => x.Tool == "vehicles.search" && x.Result.Relaxations.Count > 0).LastOrDefault();
        var content = rendered.Content;
        if (disclosures != null)
            content += "\nMình đã mở rộng " + string.Join(", ", disclosures.Result.Unmet.Select(x => x switch {
                "keyword" or "district" => "khu vực trong cùng tỉnh", "priceFrom" or "priceTo" or "dailyPriceTo" => "ngân sách",
                "transmission" => "hộp số", "fuelType" => "nhiên liệu", "brandId" => "hãng xe", _ => x }).Distinct()) + "; các xe gợi ý có thể khác điều kiện ban đầu.";
        if (scratch.Any(x => x.Result.Status is "error" or "empty") && cards.Count == 0 && blocks.Count == 0)
            content = "Mình chưa tra được kết quả phù hợp. Bạn muốn thử lại hay gặp nhân viên hỗ trợ?";
        if (rendered.Rejected || scratch.Any(x => x.Result.Unmet.Count > 0))
            await MineAsync("unmet_or_grounding", ct);
        await store.SaveAsync(conversationId, userId, state, ct);
        await db.SaveChangesAsync(ct);
        return new(content, sources, cards, final.SuggestHandoff ? [new("RequestHandoff")] : []) { Blocks = blocks, QuickReplies = quick };

        async Task<AgentStep> AskAsync(int iteration, bool force, CancellationToken cancellation)
        {
            var draftContext = await drafts.GetAsync(conversationId, userId, cancellation);
            var start = Stopwatch.StartNew();
            var response = await ai.StepAsync(new(DateTimeOffset.UtcNow.ToOffset(TimeSpan.FromHours(7)).ToString("O"), role,
                new { state.ActiveFilters, state.ShownVehicles, state.FocusVehicleId, state.LastIntent, draft = draftContext },
                compactHistory, scratch, force ? [] : schemas, iteration, force, GroundingRenderer.Facts(scratch).Keys.Take(500).ToList()), cancellation);
            documents.Add(new AssistantTrace() { ConversationId = conversationId, MessageId = messageId, Step = iteration, Tool = "llm.step",
                Status = response.Type, LatencyMs = start.ElapsedMilliseconds, Model = response.Model, Tokens = response.Tokens });
            await documents.SaveChangesAsync(cancellation);
            return response;
        }
        async Task<AgentScratch> ExecuteAsync(AgentCall call, int step, CancellationToken cancellation)
        {
            if (call.Name == "vehicles.search" && hardConstraints != null && call.Args.ValueKind == JsonValueKind.Object)
            {
                var proposed = ToolRegistry.MergeFilters(state.ActiveFilters, JsonNode.Parse(call.Args.GetRawText())!.AsObject());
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
            var result = await registry.ExecuteAsync(call, conversationId, userId, role, state, cancellation);
            lock (cache) cache[key] = result;
            var traceDb = scope.ServiceProvider.GetRequiredService<AppDbContext>();
            // A failed transactional tool may leave tracked changes after rollback. Never flush them with its trace.
            traceDb.ChangeTracker.Clear();
            var traceDocuments = scope.ServiceProvider.GetRequiredService<AssistantDocumentSession>();
            traceDocuments.Add(new AssistantTrace() { ConversationId = conversationId, MessageId = messageId, Step = step, Tool = call.Name,
                ArgsJson = RedactedArgs(call.Args), Status = result.Status, LatencyMs = start.ElapsedMilliseconds,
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
                state.ActiveFilters = ToolRegistry.MergeFilters(state.ActiveFilters, JsonNode.Parse(entry.Args.GetRawText())!.AsObject());
                hardConstraints ??= state.ActiveFilters.DeepClone().AsObject();
                state.ShownVehicles = entry.Result.Data.GetProperty("items").EnumerateArray().Select((x, i) =>
                    new ShownVehicle(i + 1, x.GetProperty("id").GetInt64(), x.GetProperty("pricePerDay").GetDecimal())).ToList();
            }
            if (entry.Tool == "vehicles.detail" && entry.Result.Data.TryGetProperty("id", out var id)) state.FocusVehicleId = id.GetInt64();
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
        foreach (var source in used)
            if (!await db.CmsPages.AnyAsync(x => x.Id == source.Id && x.IsActive && x.Version == source.Version && x.Content.Contains(source.Excerpt), ct))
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
