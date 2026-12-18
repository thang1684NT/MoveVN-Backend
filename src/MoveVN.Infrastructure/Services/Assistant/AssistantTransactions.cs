using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Storage;
using MoveVN.Application.Common.Errors;
using MoveVN.Application.Common.Exceptions;
using MoveVN.Application.Modules.Assistant;
using MoveVN.Domain.Entities;
using MoveVN.Infrastructure.Persistence;

namespace MoveVN.Infrastructure.Services.Assistant;

internal static class AssistantTransactions
{
    public static async Task<AssistantConversation> ConversationAsync(AppDbContext db, AssistantDocumentSession documents, Guid id, CancellationToken ct)
    {
        await documents.LockAsync(id, ct);
        var entity = await documents.FindAsync<AssistantConversation>(x => x.Id == id, ct)
            ?? throw new AppException(ErrorCode.NOT_FOUND);
        var link = await db.AssistantBusinessLinks.AsNoTracking().SingleOrDefaultAsync(x => x.Key == "handoff:" + id.ToString("N"), ct);
        entity.TicketId ??= link?.TicketId;
        if (entity.TicketId.HasValue)
            entity.Status = State(await TicketAsync(db, entity.TicketId.Value, ct));
        return entity;
    }

    public static async Task<SupportTicket> TicketAsync(AppDbContext db, long id, CancellationToken ct)
    {
        var query = db.Database.IsRelational()
            ? db.SupportTickets.FromSqlInterpolated($"SELECT * FROM \"SupportTickets\" WHERE id = {id} FOR UPDATE")
            : db.SupportTickets.Where(x => x.Id == id);
        var entity = await query.SingleOrDefaultAsync(ct) ?? throw new AppException(ErrorCode.NOT_FOUND);
        await db.Entry(entity).ReloadAsync(ct);
        return entity;
    }

    public static string State(SupportTicket ticket) => ticket.Status is "Closed" or "Resolved"
        ? "Closed" : ticket.AssignedStaffId.HasValue ? "StaffActive" : "WaitingForStaff";

    public static void Owner(AssistantConversation conversation, long userId)
    {
        if (conversation.UserId != userId) throw new AppException(ErrorCode.FORBIDDEN);
    }
}

public sealed class AssistantTicketGuard(AppDbContext db, AssistantDocumentSession documents, IAssistantScheduler? scheduler = null) : IAssistantTicketGuard
{
    public async Task<bool> TryQueueNotificationAsync(long ticketId,
        MoveVN.Application.Modules.Notifications.DTOs.CreateNotificationRequest request, CancellationToken ct)
    {
        if (db.Database.CurrentTransaction == null || !await db.AssistantBusinessLinks.AnyAsync(x => x.TicketId == ticketId, ct)) return false;
        db.AssistantNotifications.Add(new AssistantNotification
        {
            PayloadJson = System.Text.Json.JsonSerializer.Serialize(request, AssistantService.Json)
        });
        return true;
    }

    public async Task<IAssistantTicketLease> BeginAsync(long ticketId, long actorId, bool staff, CancellationToken ct)
    {
        var transaction = await documents.BeginAsync(ct);
        try
        {
            var id = await db.AssistantBusinessLinks.Where(x => x.TicketId == ticketId)
                .Select(x => (Guid?)x.ConversationId).FirstOrDefaultAsync(ct);
            var conversation = id.HasValue ? await AssistantTransactions.ConversationAsync(db, documents, id.Value, ct) : null;
            var ticket = await AssistantTransactions.TicketAsync(db, ticketId, ct);
            if (conversation != null && staff && ticket.AssignedStaffId != actorId)
                throw new AppException(ErrorCode.ASSISTANT_CONFLICT);
            return new Lease(db, transaction, conversation, ticket, staff && ticket.ReopenRequestedAt.HasValue, scheduler);
        }
        catch { await transaction.DisposeAsync(); throw; }
    }

    private sealed class Lease(AppDbContext db, AssistantDocumentSession.Transaction transaction,
        AssistantConversation? conversation, SupportTicket ticket, bool canReopen, IAssistantScheduler? scheduler) : IAssistantTicketLease
    {
        public bool IsAssistantTicket => conversation != null;
        public async Task CommitAsync(CancellationToken ct)
        {
            if (conversation != null)
            {
                if (conversation.Status == "Closed" && ticket.Status is not ("Closed" or "Resolved") && !canReopen)
                    throw new AppException(ErrorCode.ASSISTANT_CONFLICT);
                conversation.Status = AssistantTransactions.State(ticket);
                await db.SaveChangesAsync(ct);
            }
            await transaction.CommitAsync(ct);
            if (conversation != null) scheduler?.WakeUp();
        }
        public ValueTask DisposeAsync() => transaction.DisposeAsync();
    }
}
