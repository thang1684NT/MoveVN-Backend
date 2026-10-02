using System.Text.Json;
using MoveVN.Infrastructure.Persistence.Mongo;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Configuration;
using MoveVN.Application.Common.Exceptions;
using MoveVN.Application.Modules.Assistant;
using MoveVN.Application.Modules.Notifications.DTOs;
using MoveVN.Application.Modules.Notifications.Interfaces;
using MoveVN.Domain.Entities;
using MoveVN.Infrastructure.Persistence;

namespace MoveVN.Infrastructure.Services.Assistant;

public sealed class AssistantProcessor(AppDbContext db, AssistantDocumentSession documents, IAssistantAiClient ai, IAssistantRetrievalClient retrieval,
    IAssistantTools tools, INotificationService notifications, ILogger<AssistantProcessor> logger,
    IConfiguration? configuration = null, IAgentOrchestrator? agent = null, IAssistantEvents? events = null, AssistantCaseMiner? caseMiner = null) : IAssistantProcessor
{
    public async Task ProcessPendingAsync(CancellationToken ct)
    {
        await documents.SweepAsync(ct);
        var now = DateTime.UtcNow;
        var ids = (await documents.ListAsync<AssistantMessage>(x => x.Status == "Queued" || (x.Status == "Processing" && x.LeaseUntil < now), ct, new AssistantReadOptions(20, SortField: nameof(AssistantMessage.CreatedAt))))
            .OrderBy(x => x.CreatedAt).Select(x => x.Id).Take(20).ToList();
        foreach (var id in ids)
        {
            ct.ThrowIfCancellationRequested();
            await ProcessMessageAsync(id, ct);
        }
        var notificationIds = await db.AssistantNotifications.AsNoTracking()
            .Where(x => x.SentAt == null && x.AvailableAt <= DateTime.UtcNow)
            .OrderBy(x => x.AvailableAt).Select(x => x.Id).Take(50).ToListAsync(ct);
        foreach (var id in notificationIds) await DeliverAsync(id, ct);
    }

    public async Task ProcessMessageAsync(Guid messageId, CancellationToken ct)
    {
        var snapshot = await documents.FindAsync<AssistantMessage>(x => x.Id == messageId, ct);
        if (snapshot == null) return;
        var attempt = Guid.NewGuid();
        long userId;
        await using (var tx = await documents.BeginAsync(ct))
        {
            var conversation = await AssistantTransactions.ConversationAsync(db, documents, snapshot.ConversationId, ct);
            var message = await documents.SingleAsync<AssistantMessage>(x => x.Id == messageId, ct);
            documents.Track(message);
            if (conversation.Status != "BotActive" || (message.Status != "Queued" && !(message.Status == "Processing" && message.LeaseUntil < DateTime.UtcNow))) return;
            message.Status = "Processing";
            message.AttemptId = attempt;
            message.LeaseUntil = DateTime.UtcNow.AddMinutes(2);
            userId = conversation.UserId;
            await db.SaveChangesAsync(ct);
            await tx.CommitAsync(ct);
        }

        AssistantAnswer? answer = null;
        string? error = null;
        var stage = "History";
        try
        {
            using var timeout = CancellationTokenSource.CreateLinkedTokenSource(ct);
            timeout.CancelAfter(TimeSpan.FromSeconds(90));
            var token = timeout.Token;
            var previous = (await documents.ListAsync<AssistantMessage>(x => x.ConversationId == snapshot.ConversationId && x.Status == "Completed" && x.CreatedAt < snapshot.CreatedAt, token, new AssistantReadOptions(10, SortField: nameof(AssistantMessage.CreatedAt), Descending: true)))
                .OrderByDescending(x => x.CreatedAt).Take(10).ToList();
            var history = new List<AssistantHistoryItem>();
            foreach (var item in previous.AsEnumerable().Reverse())
            {
                history.Add(new("user", item.Content));
                var historical = AssistantService.ReadAnswer(item.ResultJson);
                if (historical != null)
                    history.Add(new("assistant", "Historical context only; recheck current facts: "
                        + historical.Content[..Math.Min(historical.Content.Length, 1500)]
                        + " Resource references: " + JsonSerializer.Serialize(historical.Cards.Select(HistoryReference), AssistantService.Json)));
            }
            history.Add(new("user", snapshot.Content));
            var faq = RentalRequirementsFaq.TryAnswer(snapshot.Content);
            if (faq != null)
            {
                stage = "RentalRequirementsFaq";
                answer = faq;
            }
            else if (configuration?["Assistant:Mode"]?.Equals("agent", StringComparison.OrdinalIgnoreCase) == true)
            {
                stage = "Agent";
                answer = await (agent ?? throw new AssistantProviderException("AI_UNAVAILABLE"))
                    .RunAsync(snapshot.ConversationId, messageId, userId, history, token);
            }
            else
            {
            stage = "Plan";
            var plan = await ai.PlanAsync(history, token);
            if (plan.Tools == null || plan.Tools.Count > 3 || string.IsNullOrWhiteSpace(plan.Query) || plan.Query.Length > 2000
                || plan.PolicyQuery is { Length: > 2000 } || (plan.PolicyQuery != null && string.IsNullOrWhiteSpace(plan.PolicyQuery)))
                throw new AssistantProviderException("AI_INVALID_RESPONSE");
            stage = "Retrieval";
            IReadOnlyList<AssistantRetrievalHit> hits;
            var retrievalFailed = false;
            // Semantic routing also covers short paraphrases and mixed requests.
            // Empty-tool legacy clients retain their existing retrieval behavior.
            var needsPolicies = plan.PolicyQuery != null || plan.Tools.Count == 0;
            if (!needsPolicies)
            {
                hits = [];
            }
            else
            {
                try { hits = await retrieval.RetrieveAsync(plan.PolicyQuery ?? plan.Query, token); }
                catch (AssistantProviderException) { hits = []; retrievalFailed = true; }
            }
            if (hits == null || hits.Count > 6) throw new AssistantProviderException("AI_INVALID_RESPONSE");
            var sources = await VerifySourcesAsync(hits, token);
            var results = new List<AssistantToolResult>();
            stage = "Tools";
            if (retrievalFailed && plan.Tools.Count < 3) results.Add(new("policies.lookup", JsonSerializer.SerializeToElement(new { lookupStatus = "unavailable" }, AssistantService.Json)));
            foreach (var tool in plan.Tools)
            {
                try { results.Add(await tools.ExecuteAsync(userId, tool, token)); }
                catch (HttpRequestException) { results.Add(Unavailable(tool.Name)); }
                catch (AssistantProviderException ex) when (ex.Code != "AI_INVALID_TOOL") { results.Add(Unavailable(tool.Name)); }
                catch (ValidationException ex)
                {
                    logger.LogWarning("Assistant tool {Tool} validation failed: {Errors}", tool.Name, string.Join("; ", ex.Errors));
                    results.Add(Unavailable(tool.Name));
                }
                catch (NotFoundException)
                {
                    results.Add(Unavailable(tool.Name));
                }
            }
            stage = "Completion";
            var completion = await ai.CompleteAsync(new(history, sources, results), token);
            stage = "Validation";
            if (string.IsNullOrWhiteSpace(completion.Content) || completion.Content.Length > 8000 || completion.Sources == null
                || completion.Sources.Any(x => x == null || !sources.Any(s => s.Id == x.Id && s.Version == x.Version)))
                throw new AssistantProviderException("AI_INVALID_RESPONSE");
            if (sources.Count > 0 && results.Count == 0 && completion.Sources.Count == 0)
                throw new AssistantProviderException("AI_MISSING_SOURCES");
            if (sources.Count == 0 && results.Count == 0 && !completion.EvidenceFree)
                throw new AssistantProviderException("AI_NO_EVIDENCE");
            await VerifySourcesAsync(hits, token);
            var actions = results.SelectMany(Actions).ToList();
            if (completion.SuggestHandoff) actions.Add(new("RequestHandoff"));
            answer = new(completion.Content.Trim(), sources.Where(s => completion.Sources.Any(x => x.Id == s.Id && x.Version == s.Version)).ToList(), results, actions);
            }
        }
        catch (OperationCanceledException) when (ct.IsCancellationRequested) { throw; }
        catch (OperationCanceledException) { error = "AI_TIMEOUT"; }
        catch (AssistantProviderException ex) { error = ex.Code; }
        catch (AppException ex) { error = ex.ErrorCode.Code; }
        catch (Exception ex)
        {
            // Exception type only: external errors can contain sensitive URLs or payloads.
            logger.LogWarning("Assistant request {MessageId} failed ({ErrorType})", messageId, ex.GetType().Name);
            error = "AI_PROCESSING_ERROR";
        }

        if (error is "AI_MISSING_SOURCES" or "AI_NO_EVIDENCE")
        {
            // No verifiable evidence: answer gracefully in-chat instead of
            // showing a red error box. Never invent content to fill the gap.
            logger.LogInformation("Assistant request {MessageId} answered gracefully ({ErrorCode})", messageId, error);
            answer = new(
                "Câu này nằm ngoài những việc mình hỗ trợ được (tìm xe, xem booking, "
                + "chính sách thuê xe, khuyến mãi). Bạn hỏi về xe, booking hoặc chính sách "
                + "giúp mình nhé — hoặc bấm Gặp nhân viên để được hỗ trợ trực tiếp.",
                new List<AssistantSource>(), new List<AssistantToolResult>(), new List<AssistantAction>());
            error = null;
        }

        if (error != null)
            logger.LogWarning("Assistant request {MessageId} failed at {Stage}: {ErrorCode}", messageId, stage, error);
        if (events != null) await events.PublishAsync(userId, snapshot.ConversationId, "Finishing", ct);

        await using var finish = await documents.BeginAsync(ct);
        var current = await AssistantTransactions.ConversationAsync(db, documents, snapshot.ConversationId, ct);
        var pending = await documents.SingleAsync<AssistantMessage>(x => x.Id == messageId, ct);
        documents.Track(pending);
        if (pending.AttemptId != attempt || pending.Status != "Processing") return;
        pending.Status = current.Status != "BotActive" ? "Cancelled" : error == null ? "Completed" : "Failed";
        pending.ResultJson = pending.Status == "Completed" ? JsonSerializer.Serialize(answer, AssistantService.Json) : null;
        pending.ErrorCode = pending.Status == "Failed" ? error : null;
        pending.CompletedAt = DateTime.UtcNow;
        pending.LeaseUntil = null;
        pending.AttemptId = null;
        if (pending.Status == "Failed" && caseMiner != null)
            await caseMiner.AddAsync(snapshot.ConversationId, messageId, error ?? "failed", snapshot.Content, ct);
        await db.SaveChangesAsync(ct);
        await finish.CommitAsync(ct);
        if (events != null) await events.PublishAsync(userId, snapshot.ConversationId, pending.Status, ct);
    }

    private async Task<List<AssistantSource>> VerifySourcesAsync(IReadOnlyList<AssistantRetrievalHit> hits, CancellationToken ct)
    {
        if (hits.Any(x => x == null || string.IsNullOrWhiteSpace(x.Excerpt) || x.Excerpt.Length > 4000))
            throw new AssistantProviderException("AI_INVALID_SOURCE");
        var ids = hits.Select(x => x.Id).Distinct().ToList();
        var pages = await db.CmsPages.AsNoTracking().Where(x => ids.Contains(x.Id) && x.IsActive).ToListAsync(ct);
        var sources = new List<AssistantSource>();
        foreach (var hit in hits)
        {
            var page = pages.SingleOrDefault(x => x.Id == hit.Id && x.Version == hit.Version);
            if (page == null || !page.Content.Contains(hit.Excerpt, StringComparison.Ordinal))
                throw new AssistantProviderException("AI_INVALID_SOURCE");
            sources.Add(new(page.Id, page.Version, page.Title, page.Slug, hit.Excerpt));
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
        foreach (var key in new[] { "id", "appliedFilters", "page", "hasMore" })
            if (result.Data.TryGetProperty(key, out var value)) data[key] = value;
        if (result.Data.TryGetProperty("items", out var items))
            data["items"] = JsonSerializer.SerializeToElement(items.EnumerateArray().Select(item =>
                item.EnumerateObject().Where(p => p.Name is "id" or "brandName" or "modelName").ToDictionary(p => p.Name, p => p.Value)));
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
