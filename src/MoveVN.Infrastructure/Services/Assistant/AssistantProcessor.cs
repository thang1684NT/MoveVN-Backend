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

namespace MoveVN.Infrastructure.Services.Assistant;

public sealed class AssistantProcessor(AppDbContext db, AssistantDocumentSession documents, IAssistantAiClient ai, IAssistantRetrievalClient retrieval,
    IAssistantTools tools, INotificationService notifications, ILogger<AssistantProcessor> logger,
    IConfiguration? configuration = null, IAgentOrchestrator? agent = null, IAssistantEvents? events = null, AssistantCaseMiner? caseMiner = null,
    IServiceScopeFactory? scopes = null, AssistantCapacityCoordinator? capacity = null,
    ConversationContextStore? contextStore = null, AssistantNluClient? nlu = null, BookingDraftService? draftService = null,
    AssistantRolloutService? rollout = null, IAssistantScheduler? scheduler = null) : IAssistantProcessor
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
                    IdempotencyKey = snapshot.ClientMessageId.ToString("N"), PayloadHash = BookingDraftService.Hash(snapshot.Content),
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
        var expectedFinalVersion = ready.Conversation.StateVersion;
        var expectedFinalDraftVersion = ready.Draft?.Version;
        string? usageJson = null;
        using (var execution = new AssistantTurnExecution(messageId, conversationId, receipt.ActorId, attempt, receipt.TurnSequence,
            receipt.AcceptedAt, receipt.DeadlineAt!.Value, receipt.StateVersion, receipt.DraftVersion, receipt.RequiredProjectionSequence))
        {
            execution.LatestMessage = snapshot.Content;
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
                    .OrderBy(x => x.CreatedAt).ThenBy(x => x.TurnSequence).TakeLast(40).ToList();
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
                answer = AssistantInputPolicy.SmallTalk(snapshot.Content);
                var options = rollout == null ? null : await rollout.GetAsync(token);
                var v3 = receipt.Variant == "v3" && (options == null || options.Enabled && !options.KillSwitch);
                receipt.Variant = v3 ? "v3" : "v2";
                execution.IsV3 = v3;
                if (v3 && scopes != null) monitor = WatchRolloutAsync(scopes, execution, work, monitorStop.Token);
                if (answer == null && v3 && nlu != null && contextStore != null)
                {
                    stage = "Understanding";
                    var state = await contextStore.LoadAsync(conversationId, receipt.ActorId, token);
                    var before = state.ActiveFilters.ToJsonString();
                    state = await nlu.UnderstandAsync(state, history, token);
                    await contextStore.SaveAsync(conversationId, receipt.ActorId, state, token);
                    if (before != state.ActiveFilters.ToJsonString() && draftService != null)
                        await draftService.InvalidateForStateChangeAsync(conversationId, receipt.ActorId, token);
                }
                if (answer == null && (v3 && agent != null || configuration?["Assistant:Mode"]?.Equals("agent", StringComparison.OrdinalIgnoreCase) == true))
                {
                    stage = "Agent";
                    answer = await (agent ?? throw new AssistantProviderException("AI_UNAVAILABLE"))
                        .RunAsync(conversationId, messageId, receipt.ActorId, history, token);
                }
                else if (answer == null)
                {
                    stage = "Plan";
                    AssistantPlan plan;
                    using (var planBudget = execution.Budget(token, 18, 18))
                        plan = await ai.PlanAsync(history, planBudget.Token);
                    if (plan.Intent == "CLARIFICATION" && plan.Tools is { Count: 0 } && string.IsNullOrWhiteSpace(plan.Query))
                        plan = plan with { Query = "clarification" };
                    if (plan.Tools == null || plan.Tools.Count > 3 || string.IsNullOrWhiteSpace(plan.Query)
                        || plan.Query.Length > 2000 || plan.PolicyQuery is { Length: > 2000 })
                        throw new AssistantProviderException("AI_INVALID_RESPONSE");
                    if (plan.Intent == "OUT_OF_SCOPE" && plan.Tools.Count == 0)
                        throw new AssistantProviderException("AI_OUT_OF_SCOPE");
                    receipt.WorkClass = plan.Tools.Count > 1 || plan.Tools.Count > 0 && plan.PolicyQuery != null ? "complex" : "business";
                    execution.WorkClass = receipt.WorkClass;
                    stage = "Retrieval";
                    IReadOnlyList<AssistantRetrievalHit> hits = [];
                    var retrievalFailed = false;
                    using (var lookupBudget = execution.Budget(token, 6, 18))
                    {
                        try
                        {
                            if (plan.PolicyQuery != null || plan.Tools.Count == 0 && plan.Intent != "CLARIFICATION")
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
                        using var toolBudget = execution.Budget(token, 8, 18);
                        try { results.Add(await tools.ExecuteAsync(receipt.ActorId, tool, toolBudget.Token)); }
                        catch (AssistantProviderException ex) when (ex.Code is not ("AI_INVALID_TOOL" or "AI_INVALID_SOURCE" or "AI_POLICY_CONFLICT")) { results.Add(Unavailable(tool.Name)); }
                        catch (HttpRequestException) { results.Add(Unavailable(tool.Name)); }
                        catch (AppException) { results.Add(Unavailable(tool.Name)); }
                    }
                    if (sources.Count == 0 && results.Count > 0 && results.All(AssistantEvidenceGuard.LookupUnavailable)) answer = Partial(results, sources);
                    else if ((SelectedVehicleAnswer(plan, results, sources, FormPeriod(plan.RentalPeriod, history)) ?? CatalogAnswer(plan, results, sources)) is { } catalogAnswer) answer = catalogAnswer;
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
                        catch (AssistantProviderException ex) when (ex.Code is "AI_TIMEOUT" or "AI_RATE_LIMITED" or "AI_PROVIDER_ERROR" or "AI_UNAVAILABLE" or "AI_INVALID_KEY")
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
                        if (sources.Count == 0 && results.Count == 0 && !IsClarification(completion.Content, history))
                            throw new AssistantProviderException("AI_NO_EVIDENCE");
                        await VerifySourcesAsync(hits, token);
                        var actions = results.SelectMany(Actions).ToList();
                        if (completion.SuggestHandoff) actions.Add(new("RequestHandoff"));
                        answer = new(completion.Content.Trim(), sources.Where(s => completion.Sources.Any(x => x.Id == s.Id && x.Version == s.Version)).ToList(),
                            results, actions) { Outcome = IsClarification(completion.Content, history) ? "clarification" : retrievalFailed ? "partial" : "answered", BusinessEvidence = results };
                        if (v3 && answer.Outcome != "clarification" && !await AssistantEvidenceGuard.VerifyAsync(ai, null, answer.Content, answer.Sources, token))
                            answer = AssistantEvidenceGuard.VerifiedExcerpts(answer.Sources, results);
                        if (v3) answer = answer with { PolicyVerified = true };
                        answer = AssistantBusinessNarrativeGuard.Apply(answer, results);
                        }
                    }
                    if (answer != null)
                    {
                        var currentPeriod = FormPeriod(plan.RentalPeriod, history);
                        answer = answer with { RentalPeriod = currentPeriod == null ? knownFormPeriod
                            : new(currentPeriod.StartAt ?? knownFormPeriod?.StartAt, currentPeriod.EndAt ?? knownFormPeriod?.EndAt) };
                    }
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
            expectedFinalVersion = execution.StateVersion;
            expectedFinalDraftVersion = execution.DraftVersion;
            if (answer != null && execution.IsV3 && !answer.PolicyVerified
                && !await AssistantEvidenceGuard.VerifyAsync(ai, null, answer.Content, answer.Sources, ct))
                answer = AssistantEvidenceGuard.VerifiedExcerpts(answer.Sources, answer.Cards);
            receipt.WorkClass = execution.WorkClass;
            usageJson = JsonSerializer.Serialize(new { tokens = execution.Tokens,
                measured = execution.WorkClass == "small_talk" || execution.UsageResponses > 0 && execution.UsageComplete,
                responses = execution.UsageResponses }, AssistantService.Json);
        }
        if (error is "AI_UNAVAILABLE" or "AI_PROVIDER_ERROR" or "AI_TIMEOUT"
            && RentalRequirementsFaq.TryAnswer(snapshot.Content) is { } clarification)
        {
            answer = clarification; error = null;
        }
        if (error == "AI_OUT_OF_SCOPE")
        {
            answer = new("Mình hỗ trợ tìm xe, đơn thuê, thanh toán và chính sách MoveVN. Bạn muốn mình giúp việc nào trong các mục này nhé?",
                [], [], []) { Outcome = "out_of_scope", QuickReplies = ["Tìm xe thuê", "Xem đơn của tôi", "Gặp nhân viên"] };
            error = null;
        }
        if (error is "AI_MISSING_SOURCES" or "AI_NO_EVIDENCE" or "AI_POLICY_CONFLICT")
        {
            answer = new(error == "AI_POLICY_CONFLICT"
                ? "Mình tìm thấy các chính sách chưa thống nhất nên chưa thể xác nhận. Bạn có muốn gặp nhân viên để kiểm tra giúp không?"
                : "Mình chưa có đủ thông tin đã xác thực để trả lời chắc chắn. Bạn cho mình biết thêm xe hoặc đơn thuê cần hỗ trợ nhé?",
                [], [], [new("RequestHandoff")]) { Outcome = error == "AI_POLICY_CONFLICT" ? "policy_conflict" : "insufficient_evidence" };
            degradationReason = error;
            error = null;
        }
        if (answer != null) answer = AssistantBusinessNarrativeGuard.Apply(answer,
            answer.BusinessEvidence.Count > 0 ? answer.BusinessEvidence : answer.Cards);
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
        active.WorkClass = receipt.WorkClass; active.Variant = receipt.Variant;
        active.StateVersion = expectedFinalVersion; active.DraftVersion = expectedFinalDraftVersion;
        active.ResultJson = usageJson;
        active.CompletedAt = pending.CompletedAt; active.AttemptId = null; active.LeaseUntil = null;
        active.UpdatedAt = DateTime.UtcNow; active.ProjectionSequence = -1;
        if (pending.Status == "Failed" && caseMiner != null)
            await caseMiner.AddAsync(conversationId, messageId, error ?? "failed", snapshot.Content, ct);
        if (degradationReason != null && caseMiner != null)
            await caseMiner.AddAsync(conversationId, messageId, degradationReason, snapshot.Content, ct);
        await finish.CommitAsync(ct);
        if (events != null) await events.PublishAsync(receipt.ActorId, conversationId, documents.ProjectionPending ? "Projecting" : pending.Status, ct);
    }

    private static bool IsClarification(string text, IReadOnlyList<AssistantHistoryItem> history)
    {
        if (text.Length > 350 || !text.TrimEnd().EndsWith('?')
            || System.Text.RegularExpressions.Regex.IsMatch(text, @"https?://|<[^>]+>")) return false;
        var folded = AssistantInputPolicy.Fold(text.TrimStart());
        if (!new[] { "ban muon", "ban can", "ban co", "ban dinh", "ban cho", "cho minh biet", "minh can", "y ban", "ban dang", "vui long" }
            .Any(folded.StartsWith)) return false;
        // Referencing a customer-supplied calendar day/amount is allowed in a
        // question. An invented price, percentage or ID still needs evidence.
        var customerNumbers = history.Where(item => item.Role == "user")
            .SelectMany(item => System.Text.RegularExpressions.Regex.Matches(item.Content, @"\d+").Cast<System.Text.RegularExpressions.Match>())
            .Select(match => match.Value).ToHashSet();
        return System.Text.RegularExpressions.Regex.Matches(text, @"\d+").Cast<System.Text.RegularExpressions.Match>()
            .All(match => customerNumbers.Contains(match.Value));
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
        IReadOnlyList<AssistantSource> sources, AssistantRentalPeriod? period)
    {
        if (plan.Intent is not ("CREATE_BOOKING" or "BOOKING_REQUEST") || plan.PolicyQuery != null
            || sources.Count != 0 || results.Count != 1 || results[0].Name != "vehicles.detail") return null;
        var data = results[0].Data;
        if (data.ValueKind != JsonValueKind.Object || !data.TryGetProperty("id", out var id) || !id.TryGetInt64(out var vehicleId) || vehicleId <= 0
            || data.TryGetProperty("lookupStatus", out var status) && status.GetString() == "unavailable") return null;
        var needsTimes = period?.StartAt != null && period.EndAt != null
            && (period.StartAt.Length == 10 || period.EndAt.Length == 10);
        var content = needsTimes
            ? "Mình đã ghi nhận xe bạn chọn cùng ngày nhận và trả. Bạn muốn nhận xe và trả xe lúc mấy giờ? Bạn cũng có thể bấm Đặt xe nhanh bên dưới; hai ngày đã được điền sẵn. Mình sẽ kiểm tra lịch trống và báo giá theo thời gian bạn chọn."
            : "Mình đã ghi nhận xe bạn chọn. Bạn bấm Đặt xe nhanh bên dưới để kiểm tra thời gian thuê và báo giá trước khi xác nhận nhé.";
        return new(content, [], results, results.SelectMany(Actions).ToList()) { Outcome = "clarification", BusinessEvidence = results };
    }

    private static AssistantAnswer? CatalogAnswer(AssistantPlan plan, IReadOnlyList<AssistantToolResult> results, IReadOnlyList<AssistantSource> sources)
    {
        if (plan.PolicyQuery != null || sources.Count != 0 || results.Count != 1 || results[0].Name != "vehicles.search") return null;
        var data = results[0].Data;
        if (data.ValueKind != JsonValueKind.Object || !data.TryGetProperty("items", out var items) || items.ValueKind != JsonValueKind.Array
            || !data.TryGetProperty("lookupStatus", out var status) || status.GetString() is not ("success" or "empty")
            || !data.TryGetProperty("availabilityChecked", out var availability) || availability.ValueKind is not (JsonValueKind.True or JsonValueKind.False)) return null;
        // A relaxed search needs an explanation of the changed constraints.
        if (data.TryGetProperty("relaxedFilters", out var relaxed) && relaxed.ValueKind == JsonValueKind.Array && relaxed.GetArrayLength() > 0
            || data.TryGetProperty("fallbackReason", out var reason) && reason.ValueKind == JsonValueKind.String && !string.IsNullOrWhiteSpace(reason.GetString())) return null;
        var content = items.GetArrayLength() > 0
            ? "Mình tìm được xe để bạn tham khảo bên dưới. Bạn bấm Đặt xe nhanh trên thẻ xe muốn thuê nhé."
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
            : sources.Count > 0 ? "Mình tìm được các nguồn chính sách bên dưới. Bạn muốn làm rõ mục nào?"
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
                PolicyKey = page.PolicyKey, PolicyScope = page.PolicyScope, EffectiveFromUtc = page.EffectiveFromUtc,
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
