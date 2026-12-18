using System.Text.Json;
using MoveVN.Infrastructure.Persistence.Mongo;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using MoveVN.Application.Common.Errors;
using MoveVN.Application.Common.Exceptions;
using MoveVN.Application.Common.Models;
using MoveVN.Application.Modules.Assistant;
using MoveVN.Application.Modules.Notifications.DTOs;
using MoveVN.Application.Modules.SupportTickets;
using MoveVN.Application.Modules.SupportTickets.Interfaces;
using MoveVN.Domain.Entities;
using MoveVN.Infrastructure.Persistence;

using MoveVN.Application.Modules.Vehicles.Services;

namespace MoveVN.Infrastructure.Services.Assistant;

public sealed class AssistantService(AppDbContext db, AssistantDocumentSession documents, IAssistantScheduler scheduler,
    ISupportTicketRepository tickets, AssistantCaseMiner? caseMiner = null, IAssistantEvents? events = null,
    AssistantRolloutService? rollout = null, IServiceScopeFactory? scopes = null, AssistantCapacityCoordinator? capacity = null) : IAssistantService
{
    internal static readonly JsonSerializerOptions Json = new(JsonSerializerDefaults.Web);

    public async Task<AssistantConversationResponse> CreateAsync(long userId, CancellationToken ct)
    {
        if (!await db.Users.AnyAsync(x => x.Id == userId, ct)) throw new AppException(ErrorCode.NOT_FOUND);
        var conversation = new AssistantConversation { UserId = userId };
        conversation.AssignedVariant = rollout != null && await rollout.IsV3Async(conversation.Id, ct) ? "v3" : "v2";
        documents.Add(conversation);
        await documents.SaveChangesAsync(ct);
        return Map(conversation);
    }

    public async Task<PagedResult<AssistantConversationResponse>> ListAsync(long userId, int page, int pageSize, CancellationToken ct)
    {
        Paging(ref page, ref pageSize);
        var count = await documents.CountAsync<AssistantConversation>(x => x.UserId == userId, ct);
        var items = await documents.ListAsync<AssistantConversation>(x => x.UserId == userId, ct,
            new AssistantReadOptions(pageSize, (page - 1) * pageSize, nameof(AssistantConversation.CreatedAt), true));
        return new() { Items = items.Select(Map).ToList(), TotalCount = count, Page = page, PageSize = pageSize };
    }

    public async Task<PagedResult<AssistantTimelineItem>> HistoryAsync(Guid id, long userId, bool staff, int page, int pageSize, CancellationToken ct)
    {
        var conversation = await FindAsync(id, ct);
        if (!(staff && conversation.TicketId.HasValue)) AssistantTransactions.Owner(conversation, userId);
        Paging(ref page, ref pageSize);
        var limit = checked(page * pageSize);
        var userMessages = await documents.ListAsync<AssistantMessage>(x => x.ConversationId == id && x.TicketMessageId == null, ct,
            new AssistantReadOptions(limit, SortField: nameof(AssistantMessage.CreatedAt)));
        var answerMessages = await documents.ListAsync<AssistantMessage>(x => x.ConversationId == id && x.Status == "Completed" && x.ResultJson != null, ct,
            new AssistantReadOptions(limit, SortField: nameof(AssistantMessage.CompletedAt)));
        var userRows = userMessages.Select(x => new TimelineRow
        {
            Key = x.Id.ToString(), Role = "user", Content = x.Content, CreatedAt = x.CreatedAt,
            Status = x.Status, ErrorCode = x.ErrorCode, RequestId = x.Id, ResultJson = null, AttachmentUrls = null
            ,ContextJson = x.ContextJson
            ,TurnSequence = x.TurnSequence, StateVersion = x.StateVersion, DraftVersion = x.DraftVersion, DeadlineAt = x.DeadlineAt
        });
        var answers = answerMessages.Select(x => new TimelineRow
        {
            Key = x.Id.ToString(), Role = "assistant", Content = "", CreatedAt = x.CompletedAt!.Value,
            Status = x.Status, ResultJson = x.ResultJson, RequestId = x.Id, AttachmentUrls = null
            ,TurnSequence = x.TurnSequence, StateVersion = x.StateVersion, DraftVersion = x.DraftVersion, DeadlineAt = x.DeadlineAt
        });
        var ticketQuery = db.TicketMessages.AsNoTracking().Where(x => x.TicketId == conversation.TicketId);
        var ticketRows = await ticketQuery.OrderBy(x => x.CreatedAt).ThenBy(x => x.Id.ToString()).Take(limit).Select(x => new TimelineRow
        {
            Key = x.Id.ToString(), Role = x.SenderId == conversation.UserId ? "user" : "staff",
            Content = x.Message, CreatedAt = x.CreatedAt, Status = "Delivered", AttachmentUrls = x.AttachmentUrls,
            ResultJson = null, RequestId = null
        }).ToListAsync(ct);
        var query = userRows.Concat(answers).Concat(ticketRows);
        var count = await documents.CountAsync<AssistantMessage>(x => x.ConversationId == id && x.TicketMessageId == null, ct)
            + await documents.CountAsync<AssistantMessage>(x => x.ConversationId == id && x.Status == "Completed" && x.ResultJson != null, ct)
            + await ticketQuery.CountAsync(ct);
        var rows = query.OrderBy(x => x.CreatedAt).ThenBy(x => x.TurnSequence ?? long.MaxValue)
            .ThenBy(x => x.Key).ThenBy(x => x.Role == "user" ? 0 : 1)
            .Skip((page - 1) * pageSize).Take(pageSize).ToList();
        var stale = new HashSet<string>();
        foreach (var row in rows.Where(x => x.ResultJson != null))
            if (!await SourcesCurrentAsync(ReadAnswer(row.ResultJson), ct)) stale.Add(row.Key);
        return new() { Items = rows.Select(x =>
        {
            var outdated = x.Role == "assistant" && stale.Contains(x.Key);
            var answer = outdated ? null : ReadAnswer(x.ResultJson);
            return new AssistantTimelineItem($"{x.Role}:{x.Key}", x.Role, outdated ? "Source changed. Please ask again." : answer?.Content ?? x.Content,
                x.CreatedAt, outdated ? "Stale" : x.Status, answer, x.RequestId, x.AttachmentUrls) {
                    TurnSequence = x.TurnSequence, StateVersion = x.StateVersion, DraftVersion = x.DraftVersion,
                    DeadlineAt = x.DeadlineAt, Phase = x.Status == "Queued" ? "Accepted" : x.Status, ProjectionStatus = "Synced", ErrorCode = x.ErrorCode,
                    Context = x.Role == "user" ? ReadContext(x.ContextJson) : null };
        }).ToList(), TotalCount = count, Page = page, PageSize = pageSize };
    }

    public async Task<AssistantMessageResponse> SendAsync(Guid id, long userId, SendAssistantMessageRequest request, CancellationToken ct)
    {
        Validate(new SendAssistantMessageValidator().Validate(request));
        await using var tx = await documents.BeginAsync(ct);
        var conversation = await AssistantTransactions.ConversationAsync(db, documents, id, ct);
        AssistantTransactions.Owner(conversation, userId);
        var content = AssistantInputPolicy.Normalize(request.Content);
        if (content.Length == 0) throw new ValidationException(["Nội dung không được để trống."]);
        var previous = await documents.FindAsync<AssistantMessage>(x => x.ConversationId == id && x.ClientMessageId == request.ClientMessageId, ct);
        if (previous != null)
        {
            if (AssistantInputPolicy.Normalize(previous.Content) != content || previous.UiLocale != request.UiLocale
                || previous.ContextJson != (request.Context == null ? null : JsonSerializer.Serialize(request.Context, Json)))
                throw new AppException(ErrorCode.ASSISTANT_CONFLICT);
            var replay = Map(previous);
            return await SourcesCurrentAsync(replay.Answer, ct) ? replay
                : replay with { Status = "Stale", Answer = null, ErrorCode = "AI_SOURCE_STALE" };
        }
        if (conversation.Status == "Closed") throw new AppException(ErrorCode.ASSISTANT_CONFLICT);
        await ValidateContextAsync(id, request.Context, ct);
        var locale = AssistantLanguage.Resolve(content, conversation.ReplyLocale, request.UiLocale);
        var message = new AssistantMessage { ConversationId = id, ClientMessageId = request.ClientMessageId, Content = content,
            ReplyLocale = locale, UiLocale = request.UiLocale,
            ContextJson = request.Context == null ? null : JsonSerializer.Serialize(request.Context, Json) };
        conversation.ReplyLocale = locale;
        if (conversation.TicketId.HasValue)
        {
            var ticket = await AssistantTransactions.TicketAsync(db, conversation.TicketId.Value, ct);
            if (AssistantTransactions.State(ticket) == "Closed") throw new AppException(ErrorCode.ASSISTANT_CONFLICT);
            var ticketMessage = new TicketMessage { TicketId = ticket.Id, SenderId = userId, Message = content };
            db.TicketMessages.Add(ticketMessage);
            await db.SaveChangesAsync(ct);
            db.AssistantBusinessLinks.Add(new() { Key = "message:" + id.ToString("N") + ":" + request.ClientMessageId.ToString("N"),
                ConversationId = id, TicketId = ticket.Id, TicketMessageId = ticketMessage.Id, ContentHash = BookingDraftService.Hash(content) });
            message.TicketMessageId = ticketMessage.Id;
            message.Status = "Delivered";
            await QueueStaffNotificationAsync(ticket, "Customer replied", ct);
        }
        else
        {
            if (db.Database.IsNpgsql()) await db.Database.ExecuteSqlRawAsync("SELECT pg_advisory_xact_lock(79130562235)", ct);
            var pending = await documents.ListAsync<AssistantMessage>(x => x.ConversationId == id && (x.Status == "Queued" || x.Status == "Processing"), ct);
            if (pending.Count >= 3)
            {
                await RecordAdmissionAsync("AI_QUEUE_BUSY", ct);
                throw new AppException(ErrorCode.ASSISTANT_QUEUE_BUSY, data: new { retryAfterSeconds = 3 });
            }
            var smallTalk = AssistantInputPolicy.SmallTalk(content);
            var workClass = smallTalk == null ? "business" : "small_talk";
            // A plain greeting on an idle conversation completes inline: no queue claim, no
            // worker round-trip, no AI call. Mirrors the processor's small-talk transforms
            // (Obligations.Complete is a no-op for small_talk, so no state load is needed).
            if (smallTalk != null && pending.Count == 0 && request.Context == null && !await db.AssistantOperationReceipts.AsNoTracking().AnyAsync(x =>
                x.ConversationId == id && x.Kind == "turn" && (x.Status == "Accepted" || x.Status == "Processing" || x.Status == "Committed"), ct))
            {
                conversation.NextTurnSequence = Math.Max(conversation.NextTurnSequence, pending.Select(x => x.TurnSequence).DefaultIfEmpty(0).Max()) + 1;
                message.TurnSequence = conversation.NextTurnSequence;
                message.WorkClass = "small_talk";
                message.StateVersion = conversation.StateVersion;
                message.DeadlineAt = message.CreatedAt.AddSeconds(60);
                message.Status = "Completed";
                message.StartedAt = message.CreatedAt;
                message.CompletedAt = DateTime.UtcNow;
                var answer = AssistantBusinessNarrativeGuard.Apply(smallTalk, []);
                answer = AssistantOutputLocalization.Apply(answer, locale);
                answer = answer with { SelectedVehicle = JsonSerializer.Deserialize<ConversationState>(conversation.StateJson, AgentJson.Options)?.SelectedVehicle };
                message.ResultJson = JsonSerializer.Serialize(answer, Json);
                var metadata = new System.Text.Json.Nodes.JsonObject {
                    ["tokens"] = 0, ["measured"] = true, ["responses"] = 0, ["outcome"] = "small_talk",
                    ["reasonCode"] = "small_talk", ["replyLocale"] = locale, ["contextLimited"] = false, ["answerSource"] = "inline" };
                db.AssistantOperationReceipts.Add(new AssistantOperationReceipt {
                    OperationId = message.Id, ActorId = userId, ConversationId = id, Kind = "turn",
                    IdempotencyKey = request.ClientMessageId.ToString("N"), PayloadHash = MessagePayloadHash(content, message.UiLocale, message.ContextJson),
                    TurnSequence = message.TurnSequence, DeadlineAt = message.DeadlineAt, AcceptedAt = message.CreatedAt,
                    StartedAt = message.StartedAt, CompletedAt = message.CompletedAt, WorkClass = "small_talk",
                    StateVersion = conversation.StateVersion, RequiredProjectionSequence = conversation.AppliedThroughSequence,
                    Variant = conversation.AssignedVariant ?? "v2", Status = "Committed", Outcome = "small_talk", ProjectionSequence = -1,
                    ResultJson = metadata.ToJsonString() });
                documents.Add(new AssistantTrace { ConversationId = id, MessageId = message.Id, Tool = "turn.completed",
                    Status = "Completed", ReplyLocale = locale, Outcome = "small_talk", ReasonCode = "small_talk",
                    LatencyMs = Math.Max(0, (long)(message.CompletedAt.Value - message.CreatedAt).TotalMilliseconds), Tokens = 0,
                    ResultSummary = JsonSerializer.Serialize(new { outcome = "small_talk", reasonCode = "small_talk" }, Json) });
                documents.Add(message);
                await db.SaveChangesAsync(ct);
                await tx.CommitAsync(ct);
                if (documents.ProjectionPending) scheduler.WakeUp();
                if (events != null) await events.PublishAsync(userId, id, documents.ProjectionPending ? "Projecting" : "Completed", ct);
                var completed = Map(message);
                return documents.ProjectionPending ? completed with { ProjectionStatus = "Pending", Phase = "Accepted" } : completed;
            }
            var now = DateTime.UtcNow;
            var running = await db.AssistantOperationReceipts.AsNoTracking().Where(x => x.Kind == "turn"
                && (x.Status == "Processing" || x.Status == "Accepted") && x.DeadlineAt > now
                && (workClass == "small_talk" ? x.WorkClass == "small_talk" : x.WorkClass != "small_talk"))
                .OrderBy(x => x.AcceptedAt).Take(256).ToListAsync(ct);
            if (pending.Count > 0 || running.Count > 0)
            {
                var samples = await db.AssistantOperationReceipts.AsNoTracking().Where(x => x.Kind == "turn"
                    && (workClass == "small_talk" ? x.WorkClass == "small_talk" : x.WorkClass == "business" || x.WorkClass == "complex")
                    && x.StartedAt != null && x.CompletedAt != null && x.AcceptedAt > DateTime.UtcNow.AddHours(-24))
                    .OrderByDescending(x => x.AcceptedAt).Take(100).ToListAsync(ct);
                var estimate = AssistantAdmissionPolicy.Estimate(workClass, samples.Select(x => x.CompletedAt!.Value - x.StartedAt!.Value));
                var wait = TimeSpan.Zero;
                foreach (var queued in pending)
                {
                    // Unknown in-flight residual is bounded by its existing hard deadline.
                    if (queued.Status == "Processing")
                        wait += TimeSpan.FromMilliseconds(Math.Max(0, ((queued.DeadlineAt ?? queued.CreatedAt.AddSeconds(60)) - DateTime.UtcNow).TotalMilliseconds));
                    else wait += AssistantAdmissionPolicy.Estimate(queued.WorkClass ?? "business", []);
                }
                // Other conversations share a bounded worker pool; estimate earliest available slot.
                var slots = capacity?.MaxConcurrentConversations ?? 2;
                var loads = new double[slots];
                foreach (var queued in running.OrderBy(x => x.Status == "Processing" ? 0 : 1).ThenBy(x => x.AcceptedAt))
                {
                    var index = Array.IndexOf(loads, loads.Min());
                    var cost = queued.Status == "Processing" ? Math.Max(0, (queued.DeadlineAt!.Value - now).TotalSeconds)
                        : AssistantAdmissionPolicy.Estimate(queued.WorkClass ?? "business", []).TotalSeconds;
                    loads[index] += cost;
                }
                var globalWait = TimeSpan.FromSeconds(loads.Min());
                if (globalWait > wait) wait = globalWait;
                if (!AssistantAdmissionPolicy.CanAdmit(wait, estimate))
                {
                    await RecordAdmissionAsync("AI_QUEUE_DEADLINE_EXCEEDED", ct);
                    throw new AppException(ErrorCode.ASSISTANT_QUEUE_DEADLINE, data: new { retryAfterSeconds = Math.Clamp((int)Math.Ceiling(wait.TotalSeconds), 1, 30) });
                }
            }
            conversation.NextTurnSequence = Math.Max(conversation.NextTurnSequence, pending.Select(x => x.TurnSequence).DefaultIfEmpty(0).Max()) + 1;
            message.TurnSequence = conversation.NextTurnSequence;
            message.DeadlineAt = message.CreatedAt.AddSeconds(60);
            message.WorkClass = workClass;
            message.StateVersion = conversation.StateVersion;
            db.AssistantOperationReceipts.Add(new AssistantOperationReceipt {
                OperationId = message.Id, ActorId = userId, ConversationId = id, Kind = "turn", IdempotencyKey = request.ClientMessageId.ToString("N"),
                PayloadHash = MessagePayloadHash(content, message.UiLocale, message.ContextJson), TurnSequence = message.TurnSequence, DeadlineAt = message.DeadlineAt,
                AcceptedAt = message.CreatedAt, WorkClass = workClass, StateVersion = conversation.StateVersion,
                RequiredProjectionSequence = conversation.AppliedThroughSequence, Variant = conversation.AssignedVariant ?? "v2" });
        }
        documents.Add(message);
        await db.SaveChangesAsync(ct);
        await tx.CommitAsync(ct);
        scheduler.WakeUp();
        var response = Map(message);
        return documents.ProjectionPending ? response with { ProjectionStatus = "Pending", Phase = "Accepted" } : response;
    }

    private async Task ValidateContextAsync(Guid conversationId, AssistantVehicleContext? context, CancellationToken ct)
    {
        if (context == null) return;
        if (!await db.Vehicles.PublicListings().AsNoTracking().AnyAsync(vehicle => vehicle.Id == context.VehicleId, ct))
            throw new AppException(ErrorCode.NOT_FOUND);
        if (context.Source != "assistant_card") return;
        var original = await documents.FindAsync<AssistantMessage>(message => message.Id == context.SourceMessageId
            && message.ConversationId == conversationId && message.Status == "Completed", ct);
        var answer = ReadAnswer(original?.ResultJson);
        if (answer == null || !answer.Cards.Any(card => card.Name.StartsWith("vehicles.", StringComparison.Ordinal)
            && ContainsVehicle(card.Data, context.VehicleId))) throw new AppException(ErrorCode.ASSISTANT_CONFLICT);
    }

    private static bool ContainsVehicle(JsonElement data, long id) => data.ValueKind == JsonValueKind.Object
        && (data.TryGetProperty("id", out var value) && value.TryGetInt64(out var found) && found == id
            || data.TryGetProperty("items", out var items) && items.ValueKind == JsonValueKind.Array
                && items.EnumerateArray().Any(item => ContainsVehicle(item, id)));

    internal static string MessagePayloadHash(string content, string? uiLocale, string? contextJson) =>
        BookingDraftService.Hash(uiLocale == null && contextJson == null ? content : JsonSerializer.Serialize(new { content, uiLocale, contextJson }, Json));

    public async Task<AssistantMessageResponse> GetMessageAsync(Guid id, Guid messageId, long userId, CancellationToken ct)
    {
        var receipt = await db.AssistantOperationReceipts.AsNoTracking().SingleOrDefaultAsync(x => x.OperationId == messageId && x.ConversationId == id && x.Kind == "turn", ct);
        if (receipt != null && receipt.ActorId != userId) throw new AppException(ErrorCode.FORBIDDEN);
        try
        {
            var conversation = await FindAsync(id, ct);
            AssistantTransactions.Owner(conversation, userId);
            var result = Map(await documents.FindAsync<AssistantMessage>(x => x.Id == messageId && x.ConversationId == id, ct)
                ?? throw new AppException(ErrorCode.NOT_FOUND));
            if (receipt != null)
                result = result with { Phase = receipt.Status == "Committed" && conversation.AppliedThroughSequence < receipt.ProjectionSequence ? "Projecting" : result.Phase,
                    StateVersion = conversation.StateVersion, DraftVersion = receipt.DraftVersion,
                    ProjectionStatus = conversation.AppliedThroughSequence < receipt.ProjectionSequence ? "Pending" : "Synced" };
            return await SourcesCurrentAsync(result.Answer, ct) ? result
                : result with { Status = "Stale", Answer = null, ErrorCode = "AI_SOURCE_STALE" };
        }
        catch (AssistantProviderException ex) when (ex.Code == "AI_STATE_SYNC_PENDING" && receipt != null)
        {
            return new(messageId, id, "", receipt.Status == "Accepted" ? "Queued" : "Processing", null, null, null, receipt.AcceptedAt) {
                TurnSequence = receipt.TurnSequence, StateVersion = receipt.StateVersion, DraftVersion = receipt.DraftVersion,
                AcceptedAt = receipt.AcceptedAt, StartedAt = receipt.StartedAt, DeadlineAt = receipt.DeadlineAt,
                Phase = receipt.Status == "Committed" ? "Projecting" : "Accepted", ProjectionStatus = "Pending",
                Diagnostics = new("AI_STATE_SYNC_PENDING", true, 3, messageId.ToString("N")) };
        }
    }

    public async Task<AssistantConversationResponse> HandoffAsync(Guid id, long userId, AssistantHandoffRequest request, CancellationToken ct)
    {
        Validate(new AssistantHandoffValidator().Validate(request));
        var customer = await (from ur in db.UserRoles join r in db.Roles on ur.RoleId equals r.Id
                              where ur.UserId == userId && r.Name == "Customer" select ur.UserId).AnyAsync(ct);
        if (!customer) throw new AppException(ErrorCode.FORBIDDEN);
        await using var tx = await documents.BeginAsync(ct);
        var conversation = await AssistantTransactions.ConversationAsync(db, documents, id, ct);
        AssistantTransactions.Owner(conversation, userId);
        if (conversation.TicketId.HasValue)
        {
            var prior = await db.AssistantBusinessLinks.AsNoTracking().SingleOrDefaultAsync(x => x.Key == "handoff:" + id.ToString("N"), ct);
            if (prior?.ContentHash != null && prior.ContentHash != HandoffHash(request)) throw new AppException(ErrorCode.ASSISTANT_CONFLICT);
            return Map(conversation);
        }
        if (conversation.Status != "BotActive") throw new AppException(ErrorCode.ASSISTANT_CONFLICT);
        var ticket = new SupportTicket
        {
            UserId = userId, TicketNumber = $"AI-{conversation.Id:N}", Category = "Assistant",
            Subject = request.Subject.Trim(), Priority = "Normal", Status = "Open"
        };
        db.SupportTickets.Add(ticket);
        await db.SaveChangesAsync(ct);
        db.TicketMessages.Add(new TicketMessage { TicketId = ticket.Id, SenderId = userId, Message = request.Message.Trim() });
        db.AssistantBusinessLinks.Add(new() { Key = "handoff:" + id.ToString("N"), ConversationId = id, TicketId = ticket.Id,
            ContentHash = HandoffHash(request) });
        conversation.TicketId = ticket.Id;
        conversation.Status = "WaitingForStaff";
        var pending = await documents.ListAsync<AssistantMessage>(x => x.ConversationId == id && (x.Status == "Queued" || x.Status == "Processing"), ct);
        foreach (var message in pending) { message.Status = "Cancelled"; message.AttemptId = null; message.LeaseUntil = null; }
        var ids = pending.Select(x => x.Id).ToArray();
        foreach (var receipt in await db.AssistantOperationReceipts.Where(x => ids.Contains(x.OperationId) && x.Kind == "turn").ToListAsync(ct))
        {
            receipt.Status = "Committed"; receipt.Outcome = "cancelled"; receipt.AttemptId = null; receipt.LeaseUntil = null;
            receipt.CompletedAt = DateTime.UtcNow; receipt.UpdatedAt = DateTime.UtcNow; receipt.ProjectionSequence = -1;
        }
        await QueueStaffNotificationAsync(ticket, "Assistant handoff", ct);
        if (caseMiner != null) await caseMiner.AddAsync(id, pending.FirstOrDefault()?.Id, "handoff", request.Message, ct);
        await db.SaveChangesAsync(ct);
        await tx.CommitAsync(ct);
        scheduler.WakeUp();
        if (events != null) await events.PublishAsync(userId, id, "Cancelled", ct);
        return Map(conversation);
    }

    public async Task FeedbackAsync(Guid id, long userId, AssistantFeedbackRequest request, CancellationToken ct)
    {
        Validate(new AssistantFeedbackValidator().Validate(request));
        await using var tx = await documents.BeginAsync(ct);
        AssistantTransactions.Owner(await AssistantTransactions.ConversationAsync(db, documents, id, ct), userId);
        var message = await documents.FindAsync<AssistantMessage>(x => x.Id == request.MessageId && x.ConversationId == id, ct)
            ?? throw new AppException(ErrorCode.NOT_FOUND);
        if (message.Status != "Completed") throw new AppException(ErrorCode.ASSISTANT_CONFLICT);
        message.Helpful = request.Helpful;
        if (!request.Helpful && caseMiner != null) await caseMiner.AddAsync(id, message.Id, "negative_feedback", message.Content, ct);
        await tx.CommitAsync(ct);
    }

    public Task<Guid?> GetTicketConversationAsync(long ticketId, CancellationToken ct) => db.AssistantBusinessLinks.AsNoTracking()
        .Where(x => x.TicketId == ticketId).Select(x => (Guid?)x.ConversationId).FirstOrDefaultAsync(ct);

    public async Task<AssistantConversationResponse?> ClaimAsync(long ticketId, long staffId, CancellationToken ct)
    {
        await using var tx = await documents.BeginAsync(ct);
        var id = await GetTicketConversationAsync(ticketId, ct);
        var conversation = id.HasValue ? await AssistantTransactions.ConversationAsync(db, documents, id.Value, ct) : null;
        var ticket = await AssistantTransactions.TicketAsync(db, ticketId, ct);
        if (ticket.Status is "Closed" or "Resolved" || (ticket.AssignedStaffId.HasValue && ticket.AssignedStaffId != staffId))
            throw new AppException(ErrorCode.ASSISTANT_CONFLICT);
        if (ticket.AssignedStaffId == null)
        {
            ticket.AssignedStaffId = staffId;
            ticket.Status = "InProgress";
            if (conversation != null) conversation.Status = "StaffActive";
            QueueNotification(ticket, ticket.UserId, "Staff accepted your support ticket", SupportTicketNotificationTarget.ForCustomer(ticket.Id));
            await db.SaveChangesAsync(ct);
        }
        await tx.CommitAsync(ct);
        scheduler.WakeUp();
        return conversation == null ? null : Map(conversation);
    }

    private async Task QueueStaffNotificationAsync(SupportTicket ticket, string title, CancellationToken ct)
    {
        var recipients = ticket.AssignedStaffId.HasValue ? new List<long> { ticket.AssignedStaffId.Value }
            : await tickets.GetStaffAndAdminUserIdsAsync(ct);
        foreach (var recipient in recipients.Distinct()) QueueNotification(ticket, recipient, title, SupportTicketNotificationTarget.ForStaff(ticket.Id));
    }

    private void QueueNotification(SupportTicket ticket, long userId, string title, string target) => db.AssistantNotifications.Add(new()
    {
        PayloadJson = JsonSerializer.Serialize(new CreateNotificationRequest
        {
            UserId = userId, Type = "SupportTicket", Title = title, Body = $"{ticket.TicketNumber}: {ticket.Subject}", Channel = "InApp",
            DataJson = JsonSerializer.Serialize(new { ticketId = ticket.Id, ticketNumber = ticket.TicketNumber, status = ticket.Status, targetPath = target }, Json)
        }, Json)
    });

    private async Task<AssistantConversation> FindAsync(Guid id, CancellationToken ct)
    {
        await using var tx = await documents.BeginAsync(ct);
        var row = await AssistantTransactions.ConversationAsync(db, documents, id, ct);
        await tx.CommitAsync(ct);
        return row;
    }
    private async Task<bool> SourcesCurrentAsync(AssistantAnswer? answer, CancellationToken ct)
    {
        return answer == null || await AssistantSourceFreshness.CurrentAsync(db, answer.Sources, ct);
    }
    internal static AssistantAnswer? ReadAnswer(string? json)
    {
        if (json == null) return null;
        try
        {
            var answer = JsonSerializer.Deserialize<AssistantAnswer>(json, Json);
            return answer?.Sources == null || answer.Cards == null || answer.Actions == null || string.IsNullOrWhiteSpace(answer.Content) ? null : answer;
        }
        catch (JsonException) { return null; }
    }
    private static AssistantConversationResponse Map(AssistantConversation x) => new(x.Id, x.Status, x.TicketId, x.CreatedAt);
    private static AssistantVehicleContext? ReadContext(string? json)
    {
        if (json == null) return null;
        try { return JsonSerializer.Deserialize<AssistantVehicleContext>(json, Json); }
        catch (JsonException) { return null; }
    }
    private static AssistantMessageResponse Map(AssistantMessage x) => new(x.Id, x.ConversationId, x.Content, x.Status, ReadAnswer(x.ResultJson), x.ErrorCode, x.TicketMessageId, x.CreatedAt) {
        Context = ReadContext(x.ContextJson),
        TurnSequence = x.TurnSequence, StateVersion = x.StateVersion, DraftVersion = x.DraftVersion,
        AcceptedAt = x.CreatedAt, StartedAt = x.StartedAt, DeadlineAt = x.DeadlineAt,
        CompletedAt = x.CompletedAt, Phase = x.Status == "Queued" ? "Accepted" : x.Status,
        ProjectionStatus = "Synced", Outcome = ReadAnswer(x.ResultJson)?.Outcome,
        Diagnostics = x.ErrorCode == null ? null : new(x.ErrorCode, x.ErrorCode is "AI_TIMEOUT" or "AI_STATE_SYNC_PENDING" or "AI_RATE_LIMITED", 3, x.Id.ToString("N")) };
    private static void Validate(FluentValidation.Results.ValidationResult result)
    {
        if (!result.IsValid) throw new ValidationException(result.Errors.Select(x => x.ErrorMessage));
    }
    private static void Paging(ref int page, ref int size) { page = Math.Clamp(page, 1, 100000); size = Math.Clamp(size, 1, 50); }
    private static string HandoffHash(AssistantHandoffRequest request) => BookingDraftService.Hash(JsonSerializer.Serialize(
        new { request.Confirmed, Subject = request.Subject.Trim(), Message = request.Message.Trim() }, Json));
    private async Task RecordAdmissionAsync(string code, CancellationToken ct)
    {
        if (scopes == null) return;
        await using var scope = scopes.CreateAsyncScope();
        var metricsDb = scope.ServiceProvider.GetRequiredService<AppDbContext>();
        var id = Guid.NewGuid();
        metricsDb.AssistantOperationReceipts.Add(new() { OperationId = id, ActorId = 0, ConversationId = Guid.Empty,
            Kind = "admission_rejected", IdempotencyKey = id.ToString("N"), PayloadHash = "", Status = "Rejected", ErrorCode = code });
        await metricsDb.SaveChangesAsync(ct);
    }
    private sealed class TimelineRow
    {
        public string? ContextJson { get; set; }
        public long? TurnSequence { get; set; }
        public int? StateVersion { get; set; }
        public int? DraftVersion { get; set; }
        public DateTime? DeadlineAt { get; set; }
        public string Key { get; set; } = "";
        public string Role { get; set; } = "";
        public string Content { get; set; } = "";
        public DateTime CreatedAt { get; set; }
        public string Status { get; set; } = "";
        public string? ErrorCode { get; set; }
        public string? ResultJson { get; set; }
        public Guid? RequestId { get; set; }
        public string? AttachmentUrls { get; set; }
    }
}
