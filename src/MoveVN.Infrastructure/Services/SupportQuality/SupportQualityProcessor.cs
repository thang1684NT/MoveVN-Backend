using System.Text.Json;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Logging;
using MoveVN.Application.Modules.Notifications.DTOs;
using MoveVN.Application.Modules.Notifications.Interfaces;
using MoveVN.Application.Modules.SupportQuality;
using MoveVN.Domain.Entities;
using MoveVN.Infrastructure.Persistence;

namespace MoveVN.Infrastructure.Services.SupportQuality;

public sealed class SupportQualityProcessor(AppDbContext db, ISupportQualityTracker tracker,
    INotificationService notifications, TimeProvider clock, ILogger<SupportQualityProcessor> logger) : ISupportQualityProcessor
{
    private DateTime Now => clock.GetUtcNow().UtcDateTime;
    public async Task TickAsync(CancellationToken ct)
    {
        // Enroll AI handoff tickets without treating automatic answers as human replies.
        var missing = await (from t in db.SupportTickets.AsNoTracking() join p in db.SupportSlaPolicies on t.Priority equals p.Priority
            where p.Enabled && t.CreatedAt >= p.ActivatedAt && !db.SupportSlaCycles.Any(c => c.TicketId == t.Id)
            orderby t.CreatedAt select t.Id).Take(100).ToListAsync(ct);
        foreach (var id in missing)
        {
            await using var lease = await tracker.BeginAsync(id, ct);
            var ticket = await db.SupportTickets.AsNoTracking().SingleAsync(x => x.Id == id, ct);
            await tracker.CreatedAsync(ticket, ct); await db.SaveChangesAsync(ct); await lease.CommitAsync(ct);
            db.ChangeTracker.Clear();
        }
        var now = Now;
        var ids = await db.SupportSlaCycles.AsNoTracking().Where(x => x.ResolvedAt == null
            && (x.NextReminderScanAt == null || x.NextReminderScanAt <= now)
            && !db.SupportSlaCycles.Any(other => other.TicketId == x.TicketId && other.Number > x.Number)
            && (x.ResolutionDueAt.AddMinutes(-x.WarningMinutes) <= now || x.FirstResponseAt == null && x.ResponseDueAt.AddMinutes(-x.WarningMinutes) <= now))
            .OrderBy(x => x.NextReminderScanAt).ThenBy(x => x.ResolutionDueAt).Select(x => x.Id).Take(200).ToListAsync(ct);
        foreach (var id in ids) await EnqueueAsync(id, ct);
        var pending = await db.SupportSlaReminders.AsNoTracking().Where(x => x.SentAt == null && x.CancelledAt == null
            && (x.RetryAt == null || x.RetryAt <= now) && (x.LeaseUntil == null || x.LeaseUntil <= now))
            .OrderBy(x => x.CreatedAt).Select(x => x.Id).Take(200).ToListAsync(ct);
        foreach (var id in pending)
        {
            try { await DeliverAsync(id, ct); }
            catch (Exception ex) when (ex is not OperationCanceledException)
            { logger.LogError(ex, "Support reminder {ReminderId} will retry", id); db.ChangeTracker.Clear(); }
        }
    }
    private async Task<List<long>> RoleUsersAsync(string roleName, CancellationToken ct) => await
        (from ur in db.UserRoles.AsNoTracking() join r in db.Roles on ur.RoleId equals r.Id join u in db.Users on ur.UserId equals u.Id
         where r.Name == roleName && u.Status == "Active" select u.Id).Distinct().ToListAsync(ct);
    private async Task EnqueueAsync(Guid id, CancellationToken ct)
    {
        var initial = await db.SupportSlaCycles.AsNoTracking().SingleAsync(x => x.Id == id, ct);
        await using var lease = await tracker.BeginAsync(initial.TicketId, ct);
        var cycle = await db.SupportSlaCycles.AsNoTracking().SingleAsync(x => x.Id == id, ct);
        var ticket = await db.SupportTickets.AsNoTracking().SingleAsync(x => x.Id == cycle.TicketId, ct);
        if (SupportQualityRules.Closed(ticket.Status) || cycle.ResolvedAt != null
            || await db.SupportSlaCycles.AnyAsync(x => x.TicketId == cycle.TicketId && x.Number > cycle.Number, ct)) return;
        var admins = await RoleUsersAsync("Admin", ct); var staff = await RoleUsersAsync("Staff", ct);
        var nextScan = Now.AddMinutes(2);
        foreach (var metric in new[] { "Response", "Resolution" })
        {
            var done = metric == "Response" ? cycle.FirstResponseAt : cycle.ResolvedAt;
            var due = metric == "Response" ? cycle.ResponseDueAt : cycle.ResolutionDueAt;
            var state = SupportQualityRules.State(due, done, Now, cycle.WarningMinutes);
            if (done is null)
            {
                var threshold = state == "Pending" ? due.AddMinutes(-cycle.WarningMinutes) : state == "DueSoon" ? due.AddTicks(1) : nextScan;
                if (threshold > Now && threshold < nextScan) nextScan = threshold;
            }
            if (state is not ("DueSoon" or "Overdue")) continue;
            var recipients = new HashSet<long>();
            if (ticket.AssignedStaffId is long assigned && (staff.Contains(assigned) || admins.Contains(assigned))) recipients.Add(assigned);
            if (state == "Overdue" || recipients.Count == 0) recipients.UnionWith(admins);
            var kind = metric + state;
            foreach (var recipient in recipients)
                if (!await db.SupportSlaReminders.AnyAsync(x => x.CycleId == id && x.Kind == kind && x.RecipientId == recipient, ct))
                    db.SupportSlaReminders.Add(new() { CycleId = id, Kind = kind, RecipientId = recipient, CreatedAt = Now });
        }
        await db.SaveChangesAsync(ct);
        await db.SupportSlaCycles.Where(x => x.Id == id).ExecuteUpdateAsync(s => s.SetProperty(x => x.NextReminderScanAt, nextScan), ct);
        await lease.CommitAsync(ct); db.ChangeTracker.Clear();
    }
    private async Task DeliverAsync(Guid id, CancellationToken ct)
    {
        var now = Now; var token = Guid.NewGuid();
        var claimed = await db.SupportSlaReminders.Where(x => x.Id == id && x.SentAt == null && x.CancelledAt == null
            && (x.RetryAt == null || x.RetryAt <= now) && (x.LeaseUntil == null || x.LeaseUntil <= now))
            .ExecuteUpdateAsync(s => s.SetProperty(x => x.LeaseToken, token).SetProperty(x => x.LeaseUntil, now.AddMinutes(2))
                .SetProperty(x => x.Attempts, x => x.Attempts + 1), ct);
        if (claimed == 0) return;
        var reminder = await db.SupportSlaReminders.AsNoTracking().SingleAsync(x => x.Id == id, ct);
        try
        {
            var cycle = await db.SupportSlaCycles.AsNoTracking().SingleAsync(x => x.Id == reminder.CycleId, ct);
            await using var lease = await tracker.BeginAsync(cycle.TicketId, ct);
            cycle = await db.SupportSlaCycles.AsNoTracking().SingleAsync(x => x.Id == reminder.CycleId, ct);
            var ticket = await db.SupportTickets.AsNoTracking().SingleAsync(x => x.Id == cycle.TicketId, ct);
            var admins = await RoleUsersAsync("Admin", ct); var staff = await RoleUsersAsync("Staff", ct);
            var admin = admins.Contains(reminder.RecipientId);
            var metric = reminder.Kind.StartsWith("Response", StringComparison.Ordinal) ? "Response" : "Resolution";
            var expected = reminder.Kind.EndsWith("Overdue", StringComparison.Ordinal) ? "Overdue" : "DueSoon";
            var due = metric == "Response" ? cycle.ResponseDueAt : cycle.ResolutionDueAt;
            var done = metric == "Response" ? cycle.FirstResponseAt : cycle.ResolvedAt;
            var eligible = admin || staff.Contains(reminder.RecipientId) && ticket.AssignedStaffId == reminder.RecipientId;
            if (!eligible || SupportQualityRules.Closed(ticket.Status) || cycle.ResolvedAt != null
                || SupportQualityRules.State(due, done, Now, cycle.WarningMinutes) != expected
                || await db.SupportSlaCycles.AnyAsync(x => x.TicketId == ticket.Id && x.Number > cycle.Number, ct))
                await db.SupportSlaReminders.Where(x => x.Id == id && x.LeaseToken == token)
                    .ExecuteUpdateAsync(s => s.SetProperty(x => x.CancelledAt, Now).SetProperty(x => x.LeaseUntil, (DateTime?)null), ct);
            else
            {
                var label = metric == "Response" ? "phản hồi đầu tiên" : "giải quyết";
                await notifications.CreateAsync(new CreateNotificationRequest { UserId = reminder.RecipientId,
                    Type = "SupportSla", Channel = "InApp", DeduplicationKey = "support-sla:" + id,
                    Title = expected == "Overdue" ? "Ticket hỗ trợ đã quá hạn" : "Ticket hỗ trợ sắp đến hạn",
                    Body = $"{ticket.TicketNumber} · Đợt {cycle.Number}: hạn {label} lúc {due.AddHours(7):HH:mm dd/MM/yyyy} (giờ Việt Nam).",
                    DataJson = JsonSerializer.Serialize(new { ticketId = ticket.Id, cycleNumber = cycle.Number, kind = reminder.Kind,
                        targetPath = (admin ? "/admin" : "/staff") + "/support-tickets/" + ticket.Id }) }, ct);
                await db.SupportSlaReminders.Where(x => x.Id == id && x.LeaseToken == token)
                    .ExecuteUpdateAsync(s => s.SetProperty(x => x.SentAt, Now).SetProperty(x => x.LeaseUntil, (DateTime?)null), ct);
            }
            await lease.CommitAsync(ct); db.ChangeTracker.Clear();
        }
        catch
        {
            var retry = Now.AddMinutes(Math.Min(60, Math.Pow(2, Math.Min(reminder.Attempts, 6))));
            await db.SupportSlaReminders.Where(x => x.Id == id && x.LeaseToken == token && x.SentAt == null)
                .ExecuteUpdateAsync(s => s.SetProperty(x => x.RetryAt, retry).SetProperty(x => x.LeaseUntil, (DateTime?)null), ct);
            throw;
        }
    }
}
