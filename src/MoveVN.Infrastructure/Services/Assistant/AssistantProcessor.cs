using System.Text.Json;
using MoveVN.Infrastructure.Persistence.Mongo;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using MoveVN.Application.Common.Exceptions;
using MoveVN.Application.Modules.Assistant;
using MoveVN.Application.Modules.Notifications.DTOs;
using MoveVN.Application.Modules.Notifications.Interfaces;
using MoveVN.Domain.Entities;
using MoveVN.Infrastructure.Persistence;

using MoveVN.Application.Modules.Vehicles.Services;

namespace MoveVN.Infrastructure.Services.Assistant;

public sealed class AssistantProcessor(AppDbContext db, AssistantDocumentSession documents, IAssistantAiClient ai, IAssistantRetrievalClient retrieval,
    IAssistantTools tools, INotificationService notifications, ILogger<AssistantProcessor> logger,
    IConfiguration? configuration = null, IAgentOrchestrator? agent = null, IAssistantEvents? events = null, AssistantCaseMiner? caseMiner = null,
    IServiceScopeFactory? scopes = null, AssistantCapacityCoordinator? capacity = null,
    ConversationContextStore? contextStore = null, AssistantNluClient? nlu = null, BookingDraftService? draftService = null,
    AssistantRolloutService? rollout = null, IAssistantScheduler? scheduler = null, AssistantAnswerCache? answerCache = null) : IAssistantProcessor
{
    public async Task ProcessPendingAsync(CancellationToken ct)
    {
        await documents.SweepAsync(ct);
        var now = DateTime.UtcNow;
        var ids = (await documents.ListAsync<AssistantMessage>(x => x.Status == "Queued" || (x.Status == "Processing" && x.LeaseUntil < now), ct, new AssistantReadOptions(20, SortField: nameof(AssistantMessage.CreatedAt))))
            .OrderBy(x => x.CreatedAt).Select(x => x.Id).Take(20).ToList();
        if (scopes != null && capacity != null)
        {
            var deadlines = await db.AssistantOperationReceipts.AsNoTracking().Where(x => ids.Contains(x.OperationId))
                .ToDictionaryAsync(x => x.OperationId, x => new { x.DeadlineAt, x.WorkClass }, ct);
            await Task.WhenAll(ids.Select(async id => {
                var scheduled = deadlines.GetValueOrDefault(id);
                var deadline = scheduled?.DeadlineAt;
                if (scheduled?.WorkClass == "small_talk")
                {
                    var acquired = await capacity.DbReads.WaitAsync(TimeSpan.FromMilliseconds(Math.Max(0, ((deadline ?? DateTime.UtcNow.AddSeconds(60)) - DateTime.UtcNow).TotalMilliseconds)), ct);
                    if (!acquired) return;
                    try
                    {
                        await using var localScope = scopes.CreateAsyncScope();
                        await localScope.ServiceProvider.GetRequiredService<IAssistantProcessor>().ProcessMessageAsync(id, ct);
                    }
                    catch (AssistantProviderException ex) when (ex.Code is "AI_STATE_SYNC_PENDING" or "AI_STALE_ATTEMPT" or "AI_STALE_CONTEXT") { }
                    finally { capacity.DbReads.Release(); }
                    return;
                }
                if (deadline <= DateTime.UtcNow)
                {
                    await using var expiredScope = scopes.CreateAsyncScope();
                    try { await expiredScope.ServiceProvider.GetRequiredService<IAssistantProcessor>().ProcessMessageAsync(id, ct); }
                    catch (AssistantProviderException ex) when (ex.Code == "AI_STATE_SYNC_PENDING") { }
                    return;
                }
                await using var permit = await capacity.AcquireAsync(deadline ?? DateTime.UtcNow.AddSeconds(60), ct);
                if (permit == null) return;
                await using var scope = scopes.CreateAsyncScope();
                using var linked = CancellationTokenSource.CreateLinkedTokenSource(ct, permit.LostToken);
                try { await scope.ServiceProvider.GetRequiredService<IAssistantProcessor>().ProcessMessageAsync(id, linked.Token); }
                catch (OperationCanceledException) when (!ct.IsCancellationRequested) { }
                catch (AssistantProviderException ex) when (ex.Code is "AI_STATE_SYNC_PENDING" or "AI_STALE_ATTEMPT" or "AI_STALE_CONTEXT") { }
            }));
        }
        else foreach (var id in ids)
        {
            ct.ThrowIfCancellationRequested();
            try { await ProcessMessageAsync(id, ct); }
            catch (AssistantProviderException ex) when (ex.Code == "AI_STATE_SYNC_PENDING") { }
        }
        var notificationIds = await db.AssistantNotifications.AsNoTracking()
            .Where(x => x.SentAt == null && x.AvailableAt <= DateTime.UtcNow)
            .OrderBy(x => x.AvailableAt).Select(x => x.Id).Take(50).ToListAsync(ct);
        foreach (var id in notificationIds) await DeliverAsync(id, ct);
        if (scheduler != null && await db.AssistantOperationReceipts.AsNoTracking().AnyAsync(x => x.Kind == "turn" && x.Status == "Accepted", ct))
            scheduler.WakeUp();
    }

    public async Task ProcessMessageAsync(Guid messageId, CancellationToken ct)
    {
        var durable = await db.AssistantOperationReceipts.AsNoTracking().SingleOrDefaultAsync(x => x.OperationId == messageId && x.Kind == "turn", ct);
        var existing = durable == null ? await documents.FindAsync<AssistantMessage>(x => x.Id == messageId, ct) : null;
        if (durable == null && existing == null) return;
        if (durable != null && durable.Status is not ("Accepted" or "Processing")) return;
        var conversationId = durable?.ConversationId ?? existing!.ConversationId;
        var attempt = Guid.NewGuid();
        AssistantMessage snapshot;
        AssistantConversationSnapshot ready;
        AssistantOperationReceipt receipt;
        await using (var claim = await documents.BeginAsync(ct))
        {
            var conversation = await AssistantTransactions.ConversationAsync(db, documents, conversationId, ct);
            ready = await documents.ReadySnapshotAsync(conversationId, ct);
            snapshot = ready.Messages.SingleOrDefault(x => x.Id == messageId)
                ?? throw new AssistantProviderException("AI_STATE_SYNC_PENDING");
            if (conversation.Status != "BotActive" || (snapshot.Status != "Queued"
                && !(snapshot.Status == "Processing" && snapshot.LeaseUntil < DateTime.UtcNow))) return;
            if (await db.AssistantOperationReceipts.AnyAsync(x => x.ConversationId == conversationId && x.Kind == "turn"
                && x.OperationId != messageId && x.TurnSequence < (durable == null ? long.MaxValue : durable.TurnSequence)
                && (x.Status == "Accepted" || x.Status == "Processing" || x.Status == "Committed"), ct)) return;
            if (ready.Messages.Any(x => x.Id != messageId && x.Status is "Queued" or "Processing"
                && (x.TurnSequence > 0 && snapshot.TurnSequence > 0 ? x.TurnSequence < snapshot.TurnSequence : x.CreatedAt < snapshot.CreatedAt))) return;
            receipt = await db.AssistantOperationReceipts.SingleOrDefaultAsync(x => x.OperationId == messageId, ct)
                ?? new AssistantOperationReceipt {
                    OperationId = messageId, ActorId = conversation.UserId, ConversationId = conversationId, Kind = "turn",
                    IdempotencyKey = snapshot.ClientMessageId.ToString("N"), PayloadHash = AssistantService.MessagePayloadHash(snapshot.Content, snapshot.UiLocale, snapshot.ContextJson),
                    AcceptedAt = snapshot.CreatedAt, TurnSequence = snapshot.TurnSequence,
                    DeadlineAt = snapshot.DeadlineAt ?? snapshot.CreatedAt.AddSeconds(60), WorkClass = snapshot.WorkClass ?? "business" };
            if (db.Entry(receipt).State == EntityState.Detached) db.AssistantOperationReceipts.Add(receipt);
            receipt.Status = "Processing"; receipt.AttemptId = attempt;
            receipt.StartedAt ??= DateTime.UtcNow; receipt.UpdatedAt = DateTime.UtcNow;
            receipt.LeaseUntil = receipt.DeadlineAt; receipt.StateVersion = ready.Conversation.StateVersion;
            receipt.DraftVersion = ready.Draft?.Version; receipt.RequiredProjectionSequence = ready.Conversation.AppliedThroughSequence;
            receipt.ProjectionSequence = -1;
            documents.Track(snapshot);
            snapshot.Status = "Processing"; snapshot.AttemptId = attempt; snapshot.LeaseUntil = receipt.DeadlineAt;
            snapshot.StartedAt ??= DateTime.UtcNow; snapshot.DeadlineAt = receipt.DeadlineAt;
            await claim.CommitAsync(ct);
        }
        AssistantAnswer? answer = null;
        string? error = null;
        var stage = "History";
        string? degradationReason = null;
        string? answerSource = null;
        var cacheablePolicyTurn = false;
        var answerFinalized = false;
        var expectedFinalVersion = ready.Conversation.StateVersion;
        var expectedFinalDraftVersion = ready.Draft?.Version;
        string? usageJson = null;
        var contextLimited = false;
        ConversationState? completedState = null;
        using (var execution = new AssistantTurnExecution(messageId, conversationId, receipt.ActorId, attempt, receipt.TurnSequence,
            receipt.AcceptedAt, receipt.DeadlineAt!.Value, receipt.StateVersion, receipt.DraftVersion, receipt.RequiredProjectionSequence))
        {
            execution.LatestMessage = snapshot.Content;
            execution.ReplyLocale = snapshot.ReplyLocale ?? AssistantLanguage.Resolve(snapshot.Content, ready.Conversation.ReplyLocale, snapshot.UiLocale);
            execution.WorkClass = receipt.WorkClass ?? "business";
            using var monitorStop = CancellationTokenSource.CreateLinkedTokenSource(ct);
            Task? monitor = null;
            try
            {
                if (execution.RemainingMs <= 0) throw new AssistantProviderException("AI_TIMEOUT");
                using var work = execution.Budget(ct, 55, 5);
                var token = work.Token;
                // A failed response does not retract the customer's request.
                // Include its user text so a retry/refinement can retain constraints.
                var previous = ready.Messages.Where(x => (x.Status == "Completed" || x.Status == "Failed") && x.Id != messageId
                    && (x.TurnSequence > 0 && snapshot.TurnSequence > 0 ? x.TurnSequence < snapshot.TurnSequence : x.CreatedAt < snapshot.CreatedAt))
                    .OrderBy(x => x.TurnSequence).ThenBy(x => x.CreatedAt)
                    .Where(x => AssistantInputPolicy.SmallTalk(x.Content) == null).ToList();
                execution.ContextLimited = previous.Count > 10;
                previous = previous.TakeLast(10).ToList();
                var history = new List<AssistantHistoryItem>();
                AssistantRentalPeriod? knownFormPeriod = null;
                foreach (var item in previous)
                {
                    history.Add(new("user", item.Content) { MessageId = item.Id, ReceivedAt = DateTime.SpecifyKind(item.CreatedAt, DateTimeKind.Utc) });
                    var historical = item.Status == "Completed" ? AssistantService.ReadAnswer(item.ResultJson) : null;
                    if (historical?.RentalPeriod is { } storedPeriod)
                        knownFormPeriod = new(storedPeriod.StartAt ?? knownFormPeriod?.StartAt, storedPeriod.EndAt ?? knownFormPeriod?.EndAt);
                    if (historical != null)
                        history.Add(new("assistant", "Historical context only; recheck live facts: "
                            + historical.Content[..Math.Min(historical.Content.Length, 1500)]
                            + " Resource references: " + JsonSerializer.Serialize(historical.Cards.Select(HistoryReference), AssistantService.Json)
                            + (historical.RentalPeriod == null ? "" : " Unconfirmed rental form dates: " + JsonSerializer.Serialize(historical.RentalPeriod, AssistantService.Json))) {
                                MessageId = item.Id, ReceivedAt = DateTime.SpecifyKind(item.CreatedAt, DateTimeKind.Utc),
                                References = JsonSerializer.SerializeToElement(historical.Cards.Select(HistoryReference), AssistantService.Json),
                                RentalPeriod = historical.RentalPeriod });
                }
                history.Add(new("user", snapshot.Content) { MessageId = snapshot.Id, ReceivedAt = DateTime.SpecifyKind(snapshot.CreatedAt, DateTimeKind.Utc) });
                var state = contextStore == null
                    ? JsonSerializer.Deserialize<ConversationState>(ready.Conversation.StateJson, AgentJson.Options) ?? new()
                    : await contextStore.LoadAsync(conversationId, receipt.ActorId, token);
                state.ReplyLocale = execution.ReplyLocale;
                var priorVehicle = state.SelectedVehicle?.Id ?? state.FocusVehicleId;
                await ApplyViewedVehicleAsync(state, snapshot, token);
                execution.StateContext = state;
                var beforeObservedFilters = state.ActiveFilters.ToJsonString();
                var beforeBlockedFields = JsonSerializer.Serialize(state.Memory.BlockedFields, AgentJson.Options);
                AssistantConversationObligations.Observe(state, snapshot.Content, messageId, receipt.TurnSequence, receipt.AcceptedAt);
                if (contextStore != null) await contextStore.SaveAsync(conversationId, receipt.ActorId, state, token);
                if ((priorVehicle != (state.SelectedVehicle?.Id ?? state.FocusVehicleId)
                    || AssistantVehicleSelection.IsClear(snapshot.Content)
                    || beforeObservedFilters != state.ActiveFilters.ToJsonString()
                    || beforeBlockedFields != JsonSerializer.Serialize(state.Memory.BlockedFields, AgentJson.Options)) && draftService != null)
                    await draftService.InvalidateForStateChangeAsync(conversationId, receipt.ActorId, token);
                answer = AssistantInputPolicy.SmallTalk(snapshot.Content);
                if (AssistantVehicleSelection.IsClear(snapshot.Content))
                {
                    state.SelectedVehicle = null; state.FocusVehicleId = null; state.BookingProgress = null;
                    state.VehicleSelectionCleared = true;
                    state.LastIntent = null;
                    answer = new(execution.ReplyLocale == "en" ? "Vehicle selection cleared. Choose another vehicle when you are ready."
                        : "Đã bỏ chọn xe. Bạn có thể chọn xe khác để tiếp tục nhé.", [], [], []) { Outcome = "clarification", ReasonCode = "VEHICLE_SELECTION_CLEARED", PolicyVerified = true };
                }
                var options = rollout == null ? null : await rollout.GetAsync(token);
                var v3 = receipt.Variant == "v3" && (options == null || options.Enabled && !options.KillSwitch);
                receipt.Variant = v3 ? "v3" : "v2";
                execution.IsV3 = v3;
                if (v3 && scopes != null) monitor = WatchRolloutAsync(scopes, execution, work, monitorStop.Token);
                // Natural date/time replies must reach the semantic planner/NLU. The
                // old booking shortcut reparsed them before the model could see them.
                if (answer == null && state.FocusVehicleId is > 0 && AssistantVehicleOverview.IsOverview(snapshot.Content))
                {
                    stage = "VehicleOverview";
                    var detail = await tools.ExecuteAsync(receipt.ActorId,
                        new("vehicles.detail", JsonSerializer.SerializeToElement(new { id = state.FocusVehicleId })), token);
                    if (AssistantVehicleOverview.Render(detail.Data, execution.ReplyLocale) is { } overview)
                    {
                        state.LastIntent = "VEHICLE_DETAIL";
                        AssistantVehicleSelection.ObserveDetail(state, detail.Data, snapshot.Content);
                        answer = new(overview, [], [detail], Actions(detail).ToList()) { Outcome = "answered", BusinessEvidence = [detail] };
                        answerSource = "catalog";
                    }
                }
                if (answer == null && !v3 && answerCache != null && snapshot.ContextJson == null && state.SelectedVehicle == null)
                {
                    stage = "AnswerCache";
                    var cached = await answerCache.GetAsync(snapshot.Content, execution.ReplyLocale, token);
                    if (cached != null && await AssistantSourceFreshness.CurrentAsync(db, cached.Sources, token))
                    {
                        answer = cached; answerSource = "cache";
                        if (cached.Sources.Any(source => source.ContentType is "GUIDE" or "FAQ"))
                            state.LastIntent = "KNOWLEDGE_GUIDE";
                    }
                }
                if (answer == null && v3 && nlu != null && contextStore != null)
                {
                    stage = "Understanding";
                    var before = state.ActiveFilters.ToJsonString();
                    var beforeVehicle = state.SelectedVehicle?.Id;
                    var beforeProgress = JsonSerializer.Serialize(state.BookingProgress, AgentJson.Options);
                    state = await nlu.UnderstandAsync(state, history, token);
                    AssistantVehicleSelection.RestoreFocus(state);
                    AssistantConversationObligations.ResolveEvidencedFields(state, messageId);
                    await contextStore.SaveAsync(conversationId, receipt.ActorId, state, token);
                    if ((before != state.ActiveFilters.ToJsonString() || beforeVehicle != state.SelectedVehicle?.Id
                        || beforeProgress != JsonSerializer.Serialize(state.BookingProgress, AgentJson.Options)) && draftService != null)
                        await draftService.InvalidateForStateChangeAsync(conversationId, receipt.ActorId, token);
                }
                if (answer == null && (v3 && agent != null || configuration?["Assistant:Mode"]?.Equals("agent", StringComparison.OrdinalIgnoreCase) == true))
                {
                    stage = "Agent";
                    try
                    {
                        answer = await (agent ?? throw new AssistantProviderException("AI_UNAVAILABLE"))
                            .RunAsync(conversationId, messageId, receipt.ActorId, history, token);
                    }
                    catch (AssistantProviderException ex) when (ex.Code == "AI_TOOLS_UNSUPPORTED")
                    {
                        // The agent propagates this preflight only before any tool has run.
                        // The legacy adapter exposes read tools only; confirmations and mutation permissions are unchanged.
                        degradationReason = ex.Code;
                    }
                }
                if (answer == null)
                {
                    stage = "Plan";
                    var selectionBeforePlan = state.SelectedVehicle?.Id;
                    AssistantPlan plan;
                    using (var planBudget = execution.Budget(token, 18, 18))
                        plan = await ai.PlanAsync(history, planBudget.Token);
                    var beforeRental = JsonSerializer.Serialize(state.BookingProgress, AgentJson.Options);
                    if (AssistantRentalUnderstanding.Apply(state, plan.RentalUpdate, snapshot.Content, messageId, receipt.TurnSequence, receipt.AcceptedAt)
                        && beforeRental != JsonSerializer.Serialize(state.BookingProgress, AgentJson.Options))
                    {
                        if (contextStore != null) await contextStore.SaveAsync(conversationId, receipt.ActorId, state, token);
                        if (draftService != null) await draftService.InvalidateForStateChangeAsync(conversationId, receipt.ActorId, token);
                    }
                    if (plan.Intent is not ("GENERAL_ADVICE" or "POLICY_QUERY" or "KNOWLEDGE_GUIDE")
                        && AssistantConversationObligations.PolicyQuery(state) is { } pendingPolicy)
                        plan = plan with { PolicyQuery = string.IsNullOrWhiteSpace(plan.PolicyQuery) ? pendingPolicy
                            : plan.PolicyQuery[..Math.Min(plan.PolicyQuery.Length, 1200)] + " " + pendingPolicy[..Math.Min(pendingPolicy.Length, 799)] };
                    if (plan.Intent == "CLARIFICATION" && plan.Tools is { Count: 0 } && string.IsNullOrWhiteSpace(plan.Query))
                        plan = plan with { Query = "clarification" };
                    if (plan.Tools == null || plan.Tools.Count > 3 || string.IsNullOrWhiteSpace(plan.Query)
                        || plan.Query.Length > 2000 || plan.PolicyQuery is { Length: > 2000 })
                        throw new AssistantProviderException("AI_INVALID_RESPONSE");
                    if (plan.Intent == "OUT_OF_SCOPE" && plan.Tools.Count == 0)
                        throw new AssistantProviderException("AI_OUT_OF_SCOPE");
                    cacheablePolicyTurn = plan.Tools is { Count: 0 } && plan.Intent is not ("CLARIFICATION" or "GENERAL_ADVICE");
                    state.LastIntent = plan.Intent ?? plan.Tools.FirstOrDefault()?.Name;
                    receipt.WorkClass = plan.Tools.Count > 1 || plan.Tools.Count > 0 && plan.PolicyQuery != null ? "complex" : "business";
                    execution.WorkClass = receipt.WorkClass;
                    stage = "Retrieval";
                    IReadOnlyList<AssistantRetrievalHit> hits = [];
                    var retrievalFailed = false;
                    using (var lookupBudget = execution.Budget(token, 6, 18))
                    {
                        try
                        {
                            if (plan.PolicyQuery != null || plan.Tools.Count == 0 && plan.Intent is not ("CLARIFICATION" or "GENERAL_ADVICE"))
                                hits = await retrieval.RetrieveAsync(plan.PolicyQuery ?? plan.Query, lookupBudget.Token);
                        }
                        catch (AssistantProviderException ex) when (ex.Code is not ("AI_INVALID_SOURCE" or "AI_POLICY_CONFLICT"))
                        { retrievalFailed = true; }
                    }
                    if (hits == null || hits.Count > 6) throw new AssistantProviderException("AI_INVALID_RESPONSE");
                    var sources = await VerifySourcesAsync(hits, token);
                    var results = new List<AssistantToolResult>();
                    if (retrievalFailed && plan.Tools.Count < 3) results.Add(Unavailable("policies.lookup"));
                    stage = "Tools";
                    foreach (var tool in plan.Tools)
                    {
                        var call = tool;
                        if (tool.Name == "vehicles.search" && tool.Arguments.ValueKind == JsonValueKind.Object)
                        {
                            AssistantSearchContext.Prepare(state, plan.Query, snapshot.Content, messageId);
                            var beforeFilters = state.ActiveFilters.ToJsonString();
                            AssistantStateReducer.Apply(state, System.Text.Json.Nodes.JsonNode.Parse(tool.Arguments.GetRawText())!.AsObject(),
                                snapshot.Content, messageId, receipt.TurnSequence, acceptedAt: receipt.AcceptedAt);
                            AssistantConversationObligations.ResolveEvidencedFields(state, messageId);
                            if (beforeFilters != state.ActiveFilters.ToJsonString() && draftService != null)
                                await draftService.InvalidateForStateChangeAsync(conversationId, receipt.ActorId, token);
                            call = tool with { Arguments = LegacySearchFilters(state) };
                        }
                        if (tool.Name == "vehicles.search" && AssistantConversationObligations.SearchNeedsClarification(state))
                        {
                            results.Add(new(tool.Name, JsonSerializer.SerializeToElement(new { lookupStatus = "clarification_required", availabilityChecked = false, items = Array.Empty<object>() })));
                            continue;
                        }
                        using var toolBudget = execution.Budget(token, 20, 18);
                        try
                        {
                            var result = await tools.ExecuteAsync(receipt.ActorId, call, toolBudget.Token);
                            results.Add(result);
                            FoldPipelineReferences(state, result);
                            if (result.Name == "vehicles.detail") AssistantVehicleSelection.ObserveDetail(state, result.Data, snapshot.Content);
                        }
                        catch (AssistantProviderException ex) when (ex.Code is not ("AI_INVALID_TOOL" or "AI_INVALID_SOURCE" or "AI_POLICY_CONFLICT")) { results.Add(Unavailable(tool.Name)); }
                        catch (OperationCanceledException) when (!token.IsCancellationRequested) { results.Add(Unavailable(tool.Name)); }
                        catch (HttpRequestException) { results.Add(Unavailable(tool.Name)); }
                        catch (ValidationException ex)
                        {
                            results.Add(new(tool.Name, JsonSerializer.SerializeToElement(new {
                                lookupStatus = "clarification_required", availabilityChecked = false, items = Array.Empty<object>(),
                                clarificationQuestion = ex.Errors.FirstOrDefault() ?? "Bạn nói rõ điều kiện tìm xe giúp mình nhé?" })));
                        }
                        catch (AppException) { results.Add(Unavailable(tool.Name)); }
                    }
                    if (contextStore != null) await contextStore.SaveAsync(conversationId, receipt.ActorId, state, token);
                    var invalidFilter = results.FirstOrDefault(result => result.Data.ValueKind == JsonValueKind.Object
                        && result.Data.TryGetProperty("lookupStatus", out var lookup) && lookup.GetString() == "clarification_required"
                        && result.Data.TryGetProperty("clarificationQuestion", out _));
                    if (invalidFilter != null)
                        answer = new(invalidFilter.Data.GetProperty("clarificationQuestion").GetString()!, [], [], []) { Outcome = "clarification", ReasonCode = "CLARIFY_FILTER" };
                    else if (sources.Count == 0 && plan.Tools.Any(t => t.Name == "vehicles.search") && AssistantConversationObligations.SearchNeedsClarification(state))
                        answer = new(AssistantLanguage.Pick("Mình cần làm rõ điều kiện tìm kiếm trước khi tìm xe tiếp.", "I need to clarify the search requirements before searching again."), [], [], []) { Outcome = "clarification" };
                    else if (sources.Count == 0 && results.Count > 0 && results.All(AssistantEvidenceGuard.LookupUnavailable)) answer = Partial(results, sources);
                    else if ((SelectedVehicleAnswer(plan, results, sources, FormPeriod(plan.RentalPeriod, history), state, snapshot.Content, receipt.AcceptedAt) ?? CatalogAnswer(plan, results, sources)) is { } catalogAnswer) answer = catalogAnswer;
                    else if (execution.RemainingMs < 8000) answer = Partial(results, sources);
                    else
                    {
                        stage = "Completion";
                        AssistantCompletion? completion = null;
                        try
                        {
                            using var finalBudget = execution.Budget(token, 10, 8);
                            completion = await ai.CompleteAsync(new(history, sources, results), finalBudget.Token);
                        }
                        catch (AssistantProviderException ex) when (ex.Code is "AI_TIMEOUT" or "AI_RATE_LIMITED" or "AI_PROVIDER_ERROR" or "AI_UNAVAILABLE" or "AI_INVALID_KEY"
                            or "AI_INVALID_RESPONSE" or "AI_REQUEST_REJECTED" or "AI_INPUT_TOO_LARGE" or "AI_CALL_BUDGET_EXCEEDED")
                        {
                            await VerifySourcesAsync(hits, token);
                            answer = Partial(results, sources);
                            degradationReason = ex.Code;
                        }
                        catch (OperationCanceledException) when (!token.IsCancellationRequested)
                        {
                            await VerifySourcesAsync(hits, token);
                            answer = Partial(results, sources);
                            degradationReason = "AI_TIMEOUT";
                        }
                        if (completion != null)
                        {
                        stage = "Validation";
                        if (string.IsNullOrWhiteSpace(completion.Content) || completion.Content.Length > 8000 || completion.Sources == null
                            || completion.Sources.Any(x => x == null || !sources.Any(s => s.Id == x.Id && s.Version == x.Version)))
                            throw new AssistantProviderException("AI_INVALID_RESPONSE");
                        if (sources.Count > 0 && completion.Sources.Count == 0 && !IsClarification(completion.Content, history))
                            throw new AssistantProviderException("AI_MISSING_SOURCES");
                        if (sources.Count == 0 && results.Count == 0 && plan.Intent != "GENERAL_ADVICE"
                            && !completion.SafeRefusal && !IsClarification(completion.Content, history))
                            throw new AssistantProviderException("AI_NO_EVIDENCE");
                        sources = await VerifySourcesAsync(hits, token);
                        var actions = results.SelectMany(Actions).ToList();
                        if (completion.SuggestHandoff) actions.Add(new("RequestHandoff"));
                        answer = new(completion.Content.Trim(), sources.Where(s => completion.Sources.Any(x => x.Id == s.Id && x.Version == s.Version)).ToList(),
                            results, actions) { Outcome = IsClarification(completion.Content, history) ? "clarification" : retrievalFailed ? "partial" : "answered", BusinessEvidence = results };
                        if (completion.SafeRefusal)
                            answer = answer with { Outcome = "partial", ReasonCode = "POLICY_UNVERIFIED", PolicyVerified = true };
                        if (answer.Outcome != "clarification" && !completion.SafeRefusal)
                        {
                            var reused = AssistantVerificationReceipt.Matches(completion.VerificationDigest, answer.Content, answer.Sources, snapshot.Content);
                            if (!reused && !await AssistantEvidenceGuard.VerifyAsync(ai, null, answer.Content, answer.Sources, token, answer.Sources.Count > 0))
                                answer = AssistantEvidenceGuard.VerifiedExcerpts(answer.Sources, results);
                            else if (answer.Sources.Count > 0)
                                answer = answer with { VerificationDigest = AssistantVerificationReceipt.Create(answer.Content, answer.Sources, snapshot.Content) };
                            logger.LogInformation("Assistant verification {Mode} for turn {TurnId}", reused ? "reused" : "checked", messageId);
                        }
                        answer = answer with { PolicyVerified = true };
                        answer = AssistantBusinessNarrativeGuard.Apply(answer, results);
                        }
                    }
                    if (answer != null && answer.ReasonCode is not ("BOOKING_DETAILS_REQUIRED" or "BOOKING_READY"))
                    {
                        var currentPeriod = state.BookingProgress is { Issue: null } rental
                            ? AssistantBookingContinuation.ProgressPeriod(rental) : FormPeriod(plan.RentalPeriod, history);
                        answer = answer with { RentalPeriod = currentPeriod == null ? (state.BookingProgress == null ? knownFormPeriod : null)
                            : new(currentPeriod.StartAt ?? knownFormPeriod?.StartAt, currentPeriod.EndAt ?? knownFormPeriod?.EndAt) };
                    }
                    if (selectionBeforePlan != state.SelectedVehicle?.Id && draftService != null)
                        await draftService.InvalidateForStateChangeAsync(conversationId, receipt.ActorId, token);
                    if (answer?.ReasonCode == "BOOKING_READY" && draftService != null)
                        answer = await PrepareConversationalBookingAsync(answer, state, conversationId, receipt.ActorId, token);
                }
            }
            catch (OperationCanceledException) when (ct.IsCancellationRequested) { throw; }
            catch (OperationCanceledException) { error = execution.V3Disabled ? "AI_V3_DISABLED" : "AI_TIMEOUT"; }
            catch (AssistantProviderException ex) { error = ex.Code; }
            catch (AppException ex) { error = ex.ErrorCode.Code; }
            catch (Exception ex)
            {
                logger.LogWarning("Assistant request {MessageId} failed at {Stage} ({ErrorType})", messageId, stage, ex.GetType().Name);
                error = "AI_PROCESSING_ERROR";
            }
            finally
            {
                monitorStop.Cancel();
                if (monitor != null) { try { await monitor; } catch (OperationCanceledException) { } }
            }
            if (answer != null && contextStore != null && execution.StateContext is ConversationState memoryState)
            {
                AssistantVehicleSelection.RestoreFocus(memoryState);
                memoryState.ReplyLocale = execution.ReplyLocale;
                answer = AssistantConversationObligations.Complete(answer, memoryState, execution.ReplyLocale);
                if (memoryState.BookingProgress is { } currentRental)
                    answer = answer with { RentalPeriodIsSnapshot = true,
                        RentalPeriod = currentRental.Issue == null && !memoryState.Memory.BlockedFields.Any(field => field.Field == "dates")
                            ? AssistantBookingContinuation.ProgressPeriod(currentRental) : null };
                if (answer.Outcome != "small_talk")
                {
                    var safeQuestion = AssistantInputPolicy.Redact(answer.Content);
                    memoryState.Memory.PendingQuestion = answer.Content.Contains('?') ? safeQuestion[..Math.Min(safeQuestion.Length, 500)] : null;
                    memoryState.Memory.Topic = memoryState.LastIntent;
                    memoryState.Memory.SourceMessageId = messageId;
                }
                await contextStore.SaveAsync(conversationId, receipt.ActorId, memoryState, ct);
            }
            expectedFinalVersion = execution.StateVersion;
            expectedFinalDraftVersion = execution.DraftVersion;
            // Bind verification to the prose actually sent to the customer, after
            // business guards, localization and pending-question composition.
            if (answer != null && error == null)
            {
                answer = FinalizeAnswer(answer, execution.ReplyLocale, execution.StateContext as ConversationState);
                answerFinalized = true;
            }
            var changedVerifiedAnswer = answer?.VerificationDigest != null
                && !AssistantVerificationReceipt.Matches(answer.VerificationDigest, answer.Content, answer.Sources, snapshot.Content);
            if (changedVerifiedAnswer) answer = answer! with { PolicyVerified = false, VerificationDigest = null };
            if (answer != null && !answer.PolicyVerified
                && !await AssistantEvidenceGuard.VerifyAsync(ai, null, answer.Content, answer.Sources, ct, changedVerifiedAnswer))
                answer = FinalizeAnswer(AssistantEvidenceGuard.VerifiedExcerpts(answer.Sources, answer.Cards),
                    execution.ReplyLocale, execution.StateContext as ConversationState);
            receipt.WorkClass = execution.WorkClass;
            completedState = execution.StateContext as ConversationState;
            contextLimited = execution.ContextLimited;
            usageJson = JsonSerializer.Serialize(new { tokens = execution.Tokens,
                measured = execution.WorkClass == "small_talk" || execution.UsageResponses > 0 && execution.UsageComplete,
                responses = execution.UsageResponses, modelCalls = execution.ModelCalls,
                modelCallsMeasured = execution.ModelCallsComplete }, AssistantService.Json);
        }
        if (error is "AI_UNAVAILABLE" or "AI_PROVIDER_ERROR" or "AI_TIMEOUT"
            && RentalRequirementsFaq.TryAnswer(snapshot.Content) is { } clarification)
        {
            answer = clarification; error = null;
        }
        if (error == "AI_OUT_OF_SCOPE")
        {
            answer = new(snapshot.ReplyLocale == "en"
                ? "I can help with vehicles, rental advice, bookings and MoveVN policies. What would you like help with?"
                : "Mình hỗ trợ tư vấn về xe, tìm xe thuê, đơn thuê và chính sách MoveVN. Bạn muốn mình giúp phần nào nhé?",
                [], [], []) { Outcome = "out_of_scope", QuickReplies = ["Tìm xe thuê", "Xem đơn của tôi", "Gặp nhân viên"] };
            error = null;
        }
        if (error is "AI_MISSING_SOURCES" or "AI_NO_EVIDENCE" or "AI_POLICY_CONFLICT")
        {
            answer = new(error == "AI_POLICY_CONFLICT"
                ? "Mình tìm thấy các chính sách chưa thống nhất nên chưa thể xác nhận. Bạn có muốn gặp nhân viên để kiểm tra giúp không?"
                : completedState?.SelectedVehicle is { } selected
                    ? $"Mình đang hỗ trợ xe {selected.Name}, nhưng chưa xác minh được thông tin bạn vừa hỏi. Bạn có thể hỏi rõ hơn hoặc nhờ nhân viên kiểm tra giúp nhé."
                    : "Mình chưa có đủ thông tin đã xác thực để trả lời chắc chắn. Bạn cho mình biết thêm xe hoặc đơn thuê cần hỗ trợ nhé?",
                [], [], [new("RequestHandoff")]) { Outcome = error == "AI_POLICY_CONFLICT" ? "policy_conflict" : "insufficient_evidence" };
            degradationReason = error;
            error = null;
        }
        if (!answerFinalized && answer != null) answer = FinalizeAnswer(answer,
            snapshot.ReplyLocale ?? AssistantLanguage.Resolve(snapshot.Content, ready.Conversation.ReplyLocale, snapshot.UiLocale), completedState);
        var reasonCode = answer?.ReasonCode ?? error ?? degradationReason ?? answer?.Outcome ?? "answered";
        var metadata = System.Text.Json.Nodes.JsonNode.Parse(usageJson ?? "{}")!.AsObject();
        var replyLocale = snapshot.ReplyLocale ?? AssistantLanguage.Resolve(snapshot.Content, ready.Conversation.ReplyLocale, snapshot.UiLocale);
        metadata["replyLocale"] = replyLocale;
        metadata["outcome"] = answer?.Outcome ?? "failed";
        metadata["reasonCode"] = reasonCode;
        metadata["contextLimited"] = contextLimited;
        if (answerSource != null) metadata["answerSource"] = answerSource;
        usageJson = metadata.ToJsonString();
        if (answer != null && answerCache != null && receipt.Variant != "v3" && error == null && answerSource == null && cacheablePolicyTurn
            && answer.Outcome == "answered" && answer.PolicyVerified && answer.Sources.Count > 0
            && answer.BusinessEvidence.Count == 0 && answer.Actions.Count == 0 && answer.RentalPeriod == null
            && snapshot.ContextJson == null && completedState?.SelectedVehicle == null && AssistantInputPolicy.Redact(snapshot.Content) == snapshot.Content)
        {
            // Only pure-policy, verified, tool-free answers become reusable. Customer data and
            // booking-dependent wording never enter the cache; sources stay re-checked at read.
            await answerCache.PutAsync(snapshot.Content, replyLocale, answer, ct);
        }
        await using var finish = await documents.BeginAsync(ct);
        var current = await AssistantTransactions.ConversationAsync(db, documents, conversationId, ct);
        var pending = await documents.SingleAsync<AssistantMessage>(x => x.Id == messageId, ct);
        var active = await db.AssistantOperationReceipts.SingleAsync(x => x.OperationId == messageId, ct);
        if (pending.AttemptId != attempt || pending.Status != "Processing" || active.AttemptId != attempt || active.Status != "Processing") return;
        if (current.StateVersion != expectedFinalVersion && answer != null) { error = "AI_STALE_CONTEXT"; answer = null; }
        pending.Status = current.Status != "BotActive" ? "Cancelled" : error == null ? "Completed" : "Failed";
        pending.ResultJson = pending.Status == "Completed" ? JsonSerializer.Serialize(answer, AssistantService.Json) : null;
        pending.ErrorCode = pending.Status == "Failed" ? error : null;
        pending.CompletedAt = DateTime.UtcNow; pending.LeaseUntil = null; pending.AttemptId = null;
        pending.StateVersion = expectedFinalVersion; pending.DraftVersion = expectedFinalDraftVersion;
        active.Status = "Committed"; active.ErrorCode = pending.ErrorCode;
        active.Outcome = pending.Status == "Cancelled" ? "cancelled" : answer?.Outcome ?? (error == null ? "answered" : "failed");
        reasonCode = pending.Status == "Cancelled" ? "CANCELLED" : pending.ErrorCode ?? reasonCode;
        metadata["outcome"] = active.Outcome;
        metadata["reasonCode"] = reasonCode;
        active.WorkClass = receipt.WorkClass; active.Variant = receipt.Variant;
        active.StateVersion = expectedFinalVersion; active.DraftVersion = expectedFinalDraftVersion;
        active.ResultJson = metadata.ToJsonString();
        active.CompletedAt = pending.CompletedAt; active.AttemptId = null; active.LeaseUntil = null;
        active.UpdatedAt = DateTime.UtcNow; active.ProjectionSequence = -1;
        documents.Add(new AssistantTrace { ConversationId = conversationId, MessageId = messageId, Tool = "turn.completed",
            Status = pending.Status, ReplyLocale = replyLocale, Outcome = active.Outcome, ReasonCode = reasonCode,
            ContextLimited = contextLimited, LatencyMs = Math.Max(0, (long)(pending.CompletedAt!.Value - receipt.AcceptedAt).TotalMilliseconds),
            Tokens = (int)Math.Min(int.MaxValue, metadata["tokens"]?.GetValue<long>() ?? 0),
            ResultSummary = JsonSerializer.Serialize(new { outcome = active.Outcome, reasonCode, contextLimited }, AssistantService.Json) });
        if (pending.Status == "Failed" && caseMiner != null)
            await caseMiner.AddAsync(conversationId, messageId, error ?? "failed", snapshot.Content, ct);
        if (degradationReason != null && caseMiner != null)
            await caseMiner.AddAsync(conversationId, messageId, degradationReason, snapshot.Content, ct);
        await finish.CommitAsync(ct);
        if (events != null) await events.PublishAsync(receipt.ActorId, conversationId, documents.ProjectionPending ? "Projecting" : pending.Status, ct);
    }

    private static AssistantAnswer FinalizeAnswer(AssistantAnswer answer, string locale, ConversationState? state)
    {
        answer = AssistantBusinessNarrativeGuard.Apply(answer, answer.BusinessEvidence.Count > 0 ? answer.BusinessEvidence : answer.Cards);
        answer = AssistantOutputLocalization.Apply(answer, locale);
        return state == null ? answer : AssistantConversationObligations.Complete(answer, state, locale) with { SelectedVehicle = state.SelectedVehicle };
    }

    private static bool IsClarification(string text, IReadOnlyList<AssistantHistoryItem> history)
    {
        if (text.Length > 350 || !text.TrimEnd().EndsWith('?')
            || System.Text.RegularExpressions.Regex.IsMatch(text, @"https?://|<[^>]+>")) return false;
        var folded = AssistantInputPolicy.Fold(text.TrimStart());
        if (!new[] { "ban muon", "ban can", "ban co", "ban dinh", "ban cho", "cho minh biet", "minh can", "y ban", "ban dang", "vui long", "would you", "could you", "can you", "do you", "which", "what", "when", "where", "please", "how many", "how much" }
            .Any(folded.StartsWith)) return false;
        // Referencing a customer-supplied calendar day/amount is allowed in a
        // question. An invented price, percentage or ID still needs evidence.
        var customerNumbers = history.Where(item => item.Role == "user")
            .SelectMany(item => System.Text.RegularExpressions.Regex.Matches(item.Content, @"\d+").Cast<System.Text.RegularExpressions.Match>())
            .Select(match => match.Value).ToHashSet();
        return System.Text.RegularExpressions.Regex.Matches(text, @"\d+").Cast<System.Text.RegularExpressions.Match>()
            .All(match => customerNumbers.Contains(match.Value));
    }

    private async Task ApplyViewedVehicleAsync(ConversationState state, AssistantMessage message, CancellationToken ct)
    {
        if (AssistantVehicleSelection.IsClear(message.Content)) return;
        var context = message.ContextJson == null ? null : JsonSerializer.Deserialize<AssistantVehicleContext>(message.ContextJson, AssistantService.Json);
        var selectedId = AssistantVehicleSelection.Resolve(state, message.Content, context);
        if (selectedId == null) return;
        var vehicle = await db.Vehicles.PublicListings().AsNoTracking().Where(vehicle => vehicle.Id == selectedId)
            .Select(vehicle => new { vehicle.Id, vehicle.PricePerDay, Name = vehicle.Brand.Name + " " + vehicle.Model.Name }).SingleOrDefaultAsync(ct);
        if (vehicle == null) { state.SelectedVehicle = null; state.FocusVehicleId = null; state.BookingProgress = null; return; }
        AssistantVehicleSelection.Set(state, new(vehicle.Id, vehicle.Name));
        if (state.ShownVehicles.All(shown => shown.Id != vehicle.Id))
            state.ShownVehicles.Add(new(state.ShownVehicles.Count + 1, vehicle.Id, vehicle.PricePerDay, vehicle.Name));
    }

    private static JsonElement LegacySearchFilters(ConversationState state)
    {
        var filters = new System.Text.Json.Nodes.JsonObject();
        foreach (var (key, value) in AssistantConversationObligations.SearchFilters(state))
        {
            var legacy = key switch { "startAt" => "startDate", "endAt" => "endDate", "seatsMin" => "seatCount", _ => key };
            if (legacy is not ("keyword" or "type" or "province" or "district" or "priceFrom" or "priceTo" or "dailyPriceTo" or "startDate" or "endDate" or "page" or "seatCount" or "transmission" or "fuelType" or "bodyType" or "sortBy")) continue;
            filters[legacy] = legacy == "seatCount" ? System.Text.Json.Nodes.JsonValue.Create(
                (state.SlotEvidence.GetValueOrDefault("seatsMin")?.Precision == "MinimumSeats" ? ">=" : "") + value?.ToString()) : value?.DeepClone();
        }
        // A single browsing day is not an availability period; preserve it in state and ask for the other endpoint.
        if ((filters["startDate"] != null) != (filters["endDate"] != null)) { filters.Remove("startDate"); filters.Remove("endDate"); }
        return JsonSerializer.SerializeToElement(filters, AssistantService.Json);
    }

    private static void FoldPipelineReferences(ConversationState state, AssistantToolResult result)
    {
        if (result.Data.ValueKind != JsonValueKind.Object || AssistantEvidenceGuard.LookupUnavailable(result)) return;
        if (result.Name == "vehicles.search" && result.Data.TryGetProperty("items", out var items) && items.ValueKind == JsonValueKind.Array)
            state.ShownVehicles = items.EnumerateArray().Where(item => item.TryGetProperty("id", out var id) && id.TryGetInt64(out _)).Select((item, index) => new ShownVehicle(index + 1,
                item.GetProperty("id").GetInt64(), item.TryGetProperty("pricePerDay", out var price) && price.TryGetDecimal(out var amount) ? amount : 0,
                (item.TryGetProperty("brandName", out var brand) ? brand.GetString() : "") + " " + (item.TryGetProperty("modelName", out var model) ? model.GetString() : ""))).ToList();
        if (result.Name == "vehicles.detail" && result.Data.TryGetProperty("id", out var focus) && focus.TryGetInt64(out var vehicleId)) state.FocusVehicleId = vehicleId;
    }

    private static async Task WatchRolloutAsync(IServiceScopeFactory scopes, AssistantTurnExecution execution,
        CancellationTokenSource work, CancellationToken stop)
    {
        try
        {
            while (!stop.IsCancellationRequested)
            {
                await Task.Delay(TimeSpan.FromSeconds(4), stop);
                using var budget = CancellationTokenSource.CreateLinkedTokenSource(stop);
                budget.CancelAfter(TimeSpan.FromSeconds(1));
                await using var scope = scopes.CreateAsyncScope();
                var options = await scope.ServiceProvider.GetRequiredService<AssistantRolloutService>().GetAsync(budget.Token);
                if (!options.Enabled || options.KillSwitch) { execution.V3Disabled = true; work.Cancel(); return; }
            }
        }
        catch (OperationCanceledException) when (stop.IsCancellationRequested) { }
        catch (Exception) { execution.V3Disabled = true; try { work.Cancel(); } catch (ObjectDisposedException) { } }
    }

    private static AssistantAnswer? SelectedVehicleAnswer(AssistantPlan plan, IReadOnlyList<AssistantToolResult> results,
        IReadOnlyList<AssistantSource> sources, AssistantRentalPeriod? period, ConversationState state, string content, DateTime acceptedAt)
    {
        if (plan.Intent == "VEHICLE_DETAIL" && plan.PolicyQuery == null && sources.Count == 0
            && results.Count == 1 && results[0].Name == "vehicles.detail"
            && AssistantVehicleOverview.Render(results[0].Data, AssistantLanguage.Current) is { } overview)
        {
            var detailVehicleId = results[0].Data.GetProperty("id").GetInt64();
            if (state.ShownVehicles.FirstOrDefault(vehicle => vehicle.Id == detailVehicleId) is { Name: { Length: > 0 } name })
                AssistantVehicleSelection.Set(state, new(detailVehicleId, name));
            return new(overview, [], results, results.SelectMany(Actions).ToList())
                { Outcome = "answered", BusinessEvidence = results };
        }
        if (plan.Intent == "VEHICLE_LICENSE" && results.Count == 1 && results[0].Name == "vehicles.detail"
            && results[0].Data.TryGetProperty("requiredLicenseClassCode", out var requiredClass)
            && requiredClass.ValueKind == JsonValueKind.String && !string.IsNullOrWhiteSpace(requiredClass.GetString()))
            return new(AssistantLanguage.Pick(
                $"Hạng GPLX yêu cầu trong cấu hình của xe này là {requiredClass.GetString()}. Hệ thống sẽ kiểm tra bằng lái tương thích khi bạn đặt xe.",
                $"This vehicle's configured required licence class is {requiredClass.GetString()}. Licence compatibility is checked when you book."),
                [], results, results.SelectMany(Actions).ToList()) { Outcome = "answered", PolicyVerified = true, BusinessEvidence = results };
        if (plan.Intent is not ("CREATE_BOOKING" or "BOOKING_REQUEST") || plan.PolicyQuery != null
            || sources.Count != 0 || results.Count != 1 || results[0].Name != "vehicles.detail") return null;
        var data = results[0].Data;
        if (data.ValueKind != JsonValueKind.Object || !data.TryGetProperty("id", out var id) || !id.TryGetInt64(out var vehicleId) || vehicleId <= 0
            || data.TryGetProperty("lookupStatus", out var status) && status.GetString() == "unavailable") return null;
        var continued = state.BookingProgress?.VehicleId == vehicleId;
        state.LastIntent = "BOOKING_REQUEST";
        AssistantVehicleSelection.Set(state, new(vehicleId, AssistantVehicleOverview.Name(
            data.TryGetProperty("brandName", out var brand) ? brand.GetString() : null,
            data.TryGetProperty("modelName", out var model) ? model.GetString() : null, null)));
        var progress = AssistantRentalUnderstanding.Current(state);
        // Older Python responses can still seed the review form, but do not grant
        // the per-slot evidence required for preparing a conversational draft.
        if (progress.Evidence.Count == 0 && period != null) AssistantBookingContinuation.MergePeriod(progress, period);
        progress.VehicleId = vehicleId;
        state.BookingProgress = progress;
        AssistantBookingContinuation.ValidateProgress(progress, acceptedAt);
        return AssistantBookingContinuation.Answer(results[0], AssistantBookingContinuation.ProgressPeriod(progress), AssistantLanguage.Current, progress, continued);
    }

    private async Task<AssistantAnswer> PrepareConversationalBookingAsync(AssistantAnswer answer, ConversationState state,
        Guid conversationId, long userId, CancellationToken ct)
    {
        var progress = state.BookingProgress!;
        if (progress.Issue != null || state.Memory.BlockedFields.Count > 0) return answer;
        if (progress.PickupMode == null)
            return answer with { Content = answer.Content.Split("\n\n")[0] + "\n\n" + AssistantLanguage.Pick(
                "Bạn tự đến nhận xe hay muốn giao xe?", "Will you collect the vehicle or request delivery?"),
                Outcome = "clarification", QuickReplies = [AssistantLanguage.Pick("Tôi tự đến nhận xe", "I will collect it"),
                    AssistantLanguage.Pick("Tôi muốn giao xe", "I need delivery")] };
        // Delivery coordinates must come from the address picker. Natural prose
        // never grants a made-up address/coordinate or an authoritative delivery fee.
        if (progress.PickupMode == "delivery") return answer;
        var patch = AssistantRentalUnderstanding.DraftPatch(state);
        if (patch == null) return answer;
        try
        {
            var existing = await draftService!.GetAsync(conversationId, userId, ct);
            var draft = await draftService.PatchAsync(conversationId, userId, existing?.Version ?? 0, patch.Value, ct);
            draft = await draftService.PrepareAsync(conversationId, userId, draft.Version, ct);
            return answer with { Content = AssistantLanguage.Pick(
                "Mình đã kiểm tra lịch và lấy báo giá hiện tại. Bạn xem thông tin bên dưới rồi bấm xác nhận nếu muốn đặt xe.",
                "Availability and the current quote have been checked. Review the details below and press confirm to book."),
                Blocks = [new("confirmCard", JsonSerializer.SerializeToElement(draft, AgentJson.Options))], QuickReplies = [] };
        }
        catch (AppException)
        {
            // The existing form exposes business validation details (licence,
            // eligibility, unavailable dates, etc.); never claim an unchecked quote.
            return answer with { Content = AssistantLanguage.Pick(
                "Mình đã ghi nhận lịch thuê, nhưng chưa hoàn tất kiểm tra điều kiện đặt xe. Bạn mở Đặt xe nhanh để xem điều kiện cần xử lý hoặc chọn lại lịch nhé.",
                "Your rental period is recorded, but booking validation is incomplete. Open Quick booking to review the requirements or change the dates."),
                Outcome = "clarification", ReasonCode = "BOOKING_VALIDATION_REQUIRED" };
        }
    }

    private static AssistantAnswer? CatalogAnswer(AssistantPlan plan, IReadOnlyList<AssistantToolResult> results, IReadOnlyList<AssistantSource> sources)
    {
        if (plan.PolicyQuery != null || sources.Count != 0 || results.Count != 1 || results[0].Name != "vehicles.search") return null;
        var data = results[0].Data;
        if (data.ValueKind != JsonValueKind.Object || !data.TryGetProperty("items", out var items) || items.ValueKind != JsonValueKind.Array
            || !data.TryGetProperty("lookupStatus", out var status) || status.GetString() is not ("success" or "empty")
            || !data.TryGetProperty("availabilityChecked", out var availability) || availability.ValueKind is not (JsonValueKind.True or JsonValueKind.False)) return null;
        // A relaxed search needs an explanation of the changed constraints.
        // Falling back from vector ranking to the same public filters does not
        // change those constraints, so catalog results still support this answer.
        if (data.TryGetProperty("relaxedFilters", out var relaxed) && relaxed.ValueKind == JsonValueKind.Array && relaxed.GetArrayLength() > 0) return null;
        var content = items.GetArrayLength() > 0
            ? AssistantCatalogCopy.Matches(data, AssistantLanguage.Current)
            : availability.GetBoolean()
                ? "Mình chưa tìm thấy xe khớp đồng thời lịch thuê và các bộ lọc đã chọn (gồm ngân sách nếu có). Kết quả này không có nghĩa tất cả xe đều bận. Bạn muốn kiểm tra riêng chiếc xe vừa xem hay điều chỉnh ngân sách?"
                : "Mình chưa tìm thấy xe khớp bộ lọc này trong danh sách hiện tại; lịch trống chưa được kiểm tra. Bạn muốn mở rộng số chỗ hoặc khu vực tìm xe không?";
        return new(content, [], results, results.SelectMany(Actions).ToList()) { Outcome = "answered", BusinessEvidence = results };
    }

    private static AssistantRentalPeriod? FormPeriod(JsonElement? proposed, IReadOnlyList<AssistantHistoryItem> history)
    {
        if (proposed is not { ValueKind: JsonValueKind.Object } period) return null;
        string? Read(string name, string proofName)
        {
            if (!period.TryGetProperty(name, out var value) || value.ValueKind != JsonValueKind.String
                || !period.TryGetProperty(proofName, out var proof) || proof.ValueKind != JsonValueKind.String) return null;
            var text = value.GetString(); var evidence = proof.GetString();
            if (string.IsNullOrWhiteSpace(text) || text.Length > 40 || string.IsNullOrWhiteSpace(evidence)
                || evidence.Length > 2000 || !history.Any(x => x.Role == "user" && x.Content.Contains(evidence, StringComparison.Ordinal))) return null;
            return DateOnly.TryParseExact(text, "yyyy-MM-dd", System.Globalization.CultureInfo.InvariantCulture,
                System.Globalization.DateTimeStyles.None, out _)
                || text.Contains('T') && (text.EndsWith('Z') || text.Length >= 6 && text[^3] == ':' && text[^6] is '+' or '-')
                    && DateTimeOffset.TryParse(text, System.Globalization.CultureInfo.InvariantCulture, System.Globalization.DateTimeStyles.None, out _)
                ? text : null;
        }
        var start = Read("startAt", "startEvidence"); var end = Read("endAt", "endEvidence");
        return start == null && end == null ? null : new(start, end);
    }

    private static AssistantAnswer Partial(IReadOnlyList<AssistantToolResult> results, IReadOnlyList<AssistantSource> sources)
    {
        var search = results.FirstOrDefault(x => x.Name == "vehicles.search" && x.Data.ValueKind == JsonValueKind.Object
            && !AssistantEvidenceGuard.LookupUnavailable(x) && x.Data.TryGetProperty("items", out var items) && items.ValueKind == JsonValueKind.Array);
        var content = search != null
            ? search.Data.GetProperty("items").GetArrayLength() > 0
                ? "Bạn xem các xe bên dưới nhé. Khi chọn xe và đủ ngày thuê, mình sẽ kiểm tra lịch trống cho bạn."
                : "Mình chưa tìm thấy xe phù hợp với các điều kiện này. Bạn muốn mở rộng khu vực hay ngân sách?"
            : sources.Count > 0 ? AssistantLanguage.Pick(
                "Phần tạo câu trả lời đang bị gián đoạn. Bạn có thể thử lại hoặc xem các nguồn bên dưới nhé.",
                "Answer generation was interrupted. Please try again or check the sources below.")
            : results.Any(x => x.Name.StartsWith("bookings.", StringComparison.Ordinal)
                && (!x.Data.TryGetProperty("lookupStatus", out var status) || status.GetString() != "unavailable"))
                ? "Thông tin đơn thuê của bạn ở bên dưới nhé. Bạn muốn kiểm tra thêm phần nào?"
                : "Mình đang bị gián đoạn khi tra cứu. Bạn thử lại sau một chút nhé; yêu cầu của bạn vẫn còn trong cuộc trò chuyện.";
        return new(content, sources, results, [new("RequestHandoff")]) { Outcome = "partial" };
    }

    private async Task<List<AssistantSource>> VerifySourcesAsync(IReadOnlyList<AssistantRetrievalHit> hits, CancellationToken ct)
    {
        if (hits.Count == 0) return [];
        if (hits.Any(x => x == null || string.IsNullOrWhiteSpace(x.Excerpt) || x.Excerpt.Length > 4000))
            throw new AssistantProviderException("AI_INVALID_SOURCE");
        var ids = hits.Select(x => x.Id).Distinct().ToList();
        var candidates = await db.CmsPages.AsNoTracking().Where(x => x.IsActive && x.Status == "PUBLISHED").ToListAsync(ct);
        var keys = candidates.Where(x => ids.Contains(x.Id) && !string.IsNullOrWhiteSpace(x.PolicyKey)).Select(x => x.PolicyKey).ToArray();
        var pages = MoveVN.Application.Modules.CmsPages.Services.CmsPolicyResolver.Resolve(candidates.Where(x => ids.Contains(x.Id) || keys.Contains(x.PolicyKey)), DateTime.UtcNow)
            .Where(x => ids.Contains(x.Id)).ToList();
        var sources = new List<AssistantSource>();
        foreach (var hit in hits)
        {
            var page = pages.SingleOrDefault(x => x.Id == hit.Id && x.Version == hit.Version);
            if (page == null || !page.Content.Contains(hit.Excerpt, StringComparison.Ordinal))
                throw new AssistantProviderException("AI_INVALID_SOURCE");
            sources.Add(new(page.Id, page.Version, page.Title, page.Slug, hit.Excerpt) {
                ContentType = page.ContentType, PolicyKey = page.PolicyKey, PolicyScope = page.PolicyScope, EffectiveFromUtc = page.EffectiveFromUtc,
                EffectiveToUtc = page.EffectiveToUtc, SupersedesPageId = page.SupersedesPageId,
                ContentHash = MoveVN.Application.Modules.CmsPages.Services.CmsPolicyResolver.ContentHash(page.Content),
                ChunkId = hit.ChunkId, RetrievedAt = DateTime.UtcNow });
        }
        return sources;
    }

    private static IEnumerable<AssistantAction> Actions(AssistantToolResult result)
    {
        if (!result.Data.TryGetProperty("id", out var resourceId)) yield break;
        if (result.Name == "bookings.detail" || result.Name == "bookings.cancellationQuote")
            yield return new("OpenBooking", result.Data.GetProperty("id").ToString());
        if (result.Name == "vehicles.detail" || result.Name == "vehicles.reviews") yield return new("OpenVehicle", result.Data.GetProperty("id").ToString());
    }

    private static AssistantToolResult Unavailable(string name) => new(name,
        JsonSerializer.SerializeToElement(new { lookupStatus = "unavailable", observedAt = DateTime.UtcNow }, AssistantService.Json));

    private static object HistoryReference(AssistantToolResult result)
    {
        var data = new Dictionary<string, JsonElement>();
        foreach (var key in new[] { "id", "brandName", "modelName", "pricePerDay", "totalDynamicPrice", "rentalDays", "observedAt", "appliedFilters", "page", "hasMore" })
            if (result.Data.TryGetProperty(key, out var value)) data[key] = value;
        if (result.Data.TryGetProperty("items", out var items))
            data["items"] = JsonSerializer.SerializeToElement(items.EnumerateArray().Select(item =>
                item.EnumerateObject().Where(p => p.Name is "id" or "brandName" or "modelName" or "pricePerDay" or "totalDynamicPrice" or "rentalDays").ToDictionary(p => p.Name, p => p.Value)));
        return new { result.Name, Data = data };
    }

    private async Task DeliverAsync(Guid id, CancellationToken ct)
    {
        var attempt = Guid.NewGuid();
        AssistantNotification row;
        await using (var tx = await db.Database.BeginTransactionAsync(ct))
        {
            var query = db.Database.IsRelational()
                ? db.AssistantNotifications.FromSqlInterpolated($"SELECT * FROM assistant_notifications WHERE id = {id} FOR UPDATE")
                : db.AssistantNotifications.Where(x => x.Id == id);
            row = await query.SingleAsync(ct);
            await db.Entry(row).ReloadAsync(ct);
            if (row.SentAt != null || row.AvailableAt > DateTime.UtcNow) return;
            row.AttemptId = attempt;
            row.Attempts++;
            row.AvailableAt = DateTime.UtcNow.AddMinutes(2);
            await db.SaveChangesAsync(ct);
            await tx.CommitAsync(ct);
        }
        try
        {
            var request = JsonSerializer.Deserialize<CreateNotificationRequest>(row.PayloadJson, AssistantService.Json)!;
            request.DeduplicationKey = $"assistant:{row.Id:N}";
            using var timeout = CancellationTokenSource.CreateLinkedTokenSource(ct);
            timeout.CancelAfter(TimeSpan.FromSeconds(30));
            await notifications.CreateAsync(request, timeout.Token);
            if (db.Database.IsRelational())
                await db.AssistantNotifications.Where(x => x.Id == id && x.AttemptId == attempt)
                    .ExecuteUpdateAsync(s => s.SetProperty(x => x.SentAt, DateTime.UtcNow), ct);
            else
            {
                row.SentAt = DateTime.UtcNow;
                await db.SaveChangesAsync(ct);
            }
        }
        catch (OperationCanceledException) when (ct.IsCancellationRequested) { throw; }
        catch (Exception ex) { logger.LogWarning("Assistant notification {Id} delivery failed ({ErrorType})", id, ex.GetType().Name); }
    }
}
