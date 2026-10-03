using System.Text.Json;
using MoveVN.Infrastructure.Persistence.Mongo;
using Microsoft.EntityFrameworkCore;
using MoveVN.Application.Common.Errors;
using MoveVN.Application.Common.Exceptions;
using MoveVN.Application.Common.Models;
using MoveVN.Application.Modules.Assistant;
using MoveVN.Application.Modules.Notifications.DTOs;
using MoveVN.Application.Modules.SupportTickets;
using MoveVN.Application.Modules.SupportTickets.Interfaces;
using MoveVN.Domain.Entities;
using MoveVN.Infrastructure.Persistence;

namespace MoveVN.Infrastructure.Services.Assistant;

public sealed class AssistantService(AppDbContext db, AssistantDocumentSession documents, IAssistantScheduler scheduler,
    ISupportTicketRepository tickets, AssistantCaseMiner? caseMiner = null, IAssistantEvents? events = null) : IAssistantService
{
    internal static readonly JsonSerializerOptions Json = new(JsonSerializerDefaults.Web);

    public async Task<AssistantConversationResponse> CreateAsync(long userId, CancellationToken ct)
    {
        if (!await db.Users.AnyAsync(x => x.Id == userId, ct)) throw new AppException(ErrorCode.NOT_FOUND);
        var conversation = new AssistantConversation { UserId = userId };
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
            Status = x.Status, RequestId = x.Id, ResultJson = null, AttachmentUrls = null
        });
        var answers = answerMessages.Select(x => new TimelineRow
        {
            Key = x.Id.ToString(), Role = "assistant", Content = "", CreatedAt = x.CompletedAt!.Value,
            Status = x.Status, ResultJson = x.ResultJson, RequestId = x.Id, AttachmentUrls = null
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
        var rows = query.OrderBy(x => x.CreatedAt).ThenBy(x => x.Key).ThenBy(x => x.Role)
            .Skip((page - 1) * pageSize).Take(pageSize).ToList();
        var stale = new HashSet<string>();
        foreach (var row in rows.Where(x => x.ResultJson != null))
            if (!await SourcesCurrentAsync(ReadAnswer(row.ResultJson), ct)) stale.Add(row.Key);
        return new() { Items = rows.Select(x =>
        {
            var outdated = x.Role == "assistant" && stale.Contains(x.Key);
            var answer = outdated ? null : ReadAnswer(x.ResultJson);
            return new AssistantTimelineItem($"{x.Role}:{x.Key}", x.Role, outdated ? "Source changed. Please ask again." : answer?.Content ?? x.Content,
                x.CreatedAt, outdated ? "Stale" : x.Status, answer, x.RequestId, x.AttachmentUrls);
        }).ToList(), TotalCount = count, Page = page, PageSize = pageSize };
    }

    public async Task<AssistantMessageResponse> SendAsync(Guid id, long userId, SendAssistantMessageRequest request, CancellationToken ct)
    {
        Validate(new SendAssistantMessageValidator().Validate(request));
        await using var tx = await documents.BeginAsync(ct);
        var conversation = await AssistantTransactions.ConversationAsync(db, documents, id, ct);
        AssistantTransactions.Owner(conversation, userId);
        var content = request.Content.Trim();
        var previous = await documents.FindAsync<AssistantMessage>(x => x.ConversationId == id && x.ClientMessageId == request.ClientMessageId, ct);
        if (previous != null)
        {
            if (previous.Content != content) throw new AppException(ErrorCode.ASSISTANT_CONFLICT);
            var replay = Map(previous);
            return await SourcesCurrentAsync(replay.Answer, ct) ? replay
                : replay with { Status = "Stale", Answer = null, ErrorCode = "AI_SOURCE_STALE" };
        }
        if (conversation.Status == "Closed") throw new AppException(ErrorCode.ASSISTANT_CONFLICT);
        var message = new AssistantMessage { ConversationId = id, ClientMessageId = request.ClientMessageId, Content = content };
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
        else if (await documents.AnyAsync<AssistantMessage>(x => x.ConversationId == id && (x.Status == "Queued" || x.Status == "Processing"), ct))
            throw new AppException(ErrorCode.ASSISTANT_CONFLICT);
        documents.Add(message);
        await db.SaveChangesAsync(ct);
        await tx.CommitAsync(ct);
        scheduler.WakeUp();
        return Map(message);
    }

    public async Task<AssistantMessageResponse> GetMessageAsync(Guid id, Guid messageId, long userId, CancellationToken ct)
    {
        AssistantTransactions.Owner(await FindAsync(id, ct), userId);
        var result = Map(await documents.FindAsync<AssistantMessage>(x => x.Id == messageId && x.ConversationId == id, ct)
            ?? throw new AppException(ErrorCode.NOT_FOUND));
        return await SourcesCurrentAsync(result.Answer, ct) ? result
            : result with { Status = "Stale", Answer = null, ErrorCode = "AI_SOURCE_STALE" };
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
        if (conversation.TicketId.HasValue) return Map(conversation);
        if (conversation.Status != "BotActive") throw new AppException(ErrorCode.ASSISTANT_CONFLICT);
        var ticket = new SupportTicket
        {
            UserId = userId, TicketNumber = $"AI-{conversation.Id:N}", Category = "Assistant",
            Subject = request.Subject.Trim(), Priority = "Normal", Status = "Open"
        };
        db.SupportTickets.Add(ticket);
        await db.SaveChangesAsync(ct);
        db.TicketMessages.Add(new TicketMessage { TicketId = ticket.Id, SenderId = userId, Message = request.Message.Trim() });
        db.AssistantBusinessLinks.Add(new() { Key = "handoff:" + id.ToString("N"), ConversationId = id, TicketId = ticket.Id });
        conversation.TicketId = ticket.Id;
        conversation.Status = "WaitingForStaff";
        var pending = await documents.ListAsync<AssistantMessage>(x => x.ConversationId == id && (x.Status == "Queued" || x.Status == "Processing"), ct);
        foreach (var message in pending) { message.Status = "Cancelled"; message.AttemptId = null; message.LeaseUntil = null; }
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
        if (answer == null || answer.Sources.Count == 0) return true;
        var ids = answer.Sources.Select(x => x.Id).ToList();
        var pages = await db.CmsPages.AsNoTracking().Where(x => ids.Contains(x.Id) && x.IsActive).ToListAsync(ct);
        return answer.Sources.All(s => pages.Any(p => p.Id == s.Id && p.Version == s.Version
            && p.Slug == s.Slug && p.Content.Contains(s.Excerpt, StringComparison.Ordinal)));
    }
    internal static AssistantAnswer? ReadAnswer(string? json) => json == null ? null : JsonSerializer.Deserialize<AssistantAnswer>(json, Json);
    private static AssistantConversationResponse Map(AssistantConversation x) => new(x.Id, x.Status, x.TicketId, x.CreatedAt);
    private static AssistantMessageResponse Map(AssistantMessage x) => new(x.Id, x.ConversationId, x.Content, x.Status, ReadAnswer(x.ResultJson), x.ErrorCode, x.TicketMessageId, x.CreatedAt);
    private static void Validate(FluentValidation.Results.ValidationResult result)
    {
        if (!result.IsValid) throw new ValidationException(result.Errors.Select(x => x.ErrorMessage));
    }
    private static void Paging(ref int page, ref int size) { page = Math.Clamp(page, 1, 100000); size = Math.Clamp(size, 1, 50); }
    private sealed class TimelineRow
    {
        public string Key { get; set; } = "";
        public string Role { get; set; } = "";
        public string Content { get; set; } = "";
        public DateTime CreatedAt { get; set; }
        public string Status { get; set; } = "";
        public string? ResultJson { get; set; }
        public Guid? RequestId { get; set; }
        public string? AttachmentUrls { get; set; }
    }
}
