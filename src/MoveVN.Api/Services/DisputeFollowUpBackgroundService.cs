using System.Text.Json;
using Microsoft.EntityFrameworkCore;
using MoveVN.Application.Modules.Disputes.DTOs;
using MoveVN.Application.Modules.Disputes.Services;
using MoveVN.Application.Modules.Notifications.DTOs;
using MoveVN.Application.Modules.Notifications.Interfaces;
using MoveVN.Application.Modules.SystemConfigs.DTOs;
using MoveVN.Application.Modules.SystemConfigs.Interfaces;
using MoveVN.Domain.Entities;
using MoveVN.Infrastructure.Persistence;

namespace MoveVN.Api.Services;

public sealed class DisputeFollowUpBackgroundService(IServiceScopeFactory scopes, ILogger<DisputeFollowUpBackgroundService> logger) : BackgroundService
{
    protected override async Task ExecuteAsync(CancellationToken ct)
    {
        using var timer = new PeriodicTimer(TimeSpan.FromMinutes(5));
        try
        {
            do
            {
                try
                {
                    using var scope = scopes.CreateScope();
                    var config = scope.ServiceProvider.GetRequiredService<ISystemConfigService>();
                    if (!await config.GetBoolAsync(SystemConfigKeys.DisputeFollowUpEnabled, true, ct)) continue;
                    await ProcessAsync(scope.ServiceProvider.GetRequiredService<AppDbContext>(),
                        scope.ServiceProvider.GetRequiredService<INotificationService>(), DateTime.UtcNow,
                        await config.GetIntAsync(SystemConfigKeys.DisputeResponseHours, 72, ct),
                        await config.GetIntAsync(SystemConfigKeys.DisputeSettlementHours, 72, ct), ct);
                }
                catch (Exception ex) when (ex is not OperationCanceledException)
                { logger.LogError(ex, "Không theo dõi được tranh chấp quá hạn; sẽ thử ở lượt quét sau."); }
            } while (await timer.WaitForNextTickAsync(ct));
        }
        catch (OperationCanceledException) when (ct.IsCancellationRequested) { }
    }

    internal async Task ProcessAsync(AppDbContext db, INotificationService notifications, DateTime now, int responseHours, int settlementHours, CancellationToken ct)
    {
        // Keyset pagination prevents an old case from starving more recent cases.
        long after = 0;
        while (true)
        {
            var ids = await db.Disputes.AsNoTracking().Where(d => d.Id > after && d.Status != "Resolved" && !d.IsTrafficFine
                && !db.Reports.Any(r => r.Id == d.ReportId && r.ReportType == "TrafficFine"))
                .OrderBy(d => d.Id).Select(d => d.Id).Take(50).ToListAsync(ct);
            if (ids.Count == 0) break;
            foreach (var id in ids)
            {
                try
                {
                    var dispute = await db.Disputes.SingleAsync(d => d.Id == id, ct);
                    if (dispute.Status == "Resolved") continue;
                    var item = new DisputeListItem {
                        Status = dispute.Status, UpdatedAt = dispute.UpdatedAt, DecisionIssuedAt = dispute.DecisionIssuedAt,
                        EvidenceRequestedAt = dispute.EvidenceRequestedAt, EscalatedAt = dispute.EscalatedAt,
                        CustomerAcceptedAt = dispute.CustomerAcceptedAt, OwnerAcceptedAt = dispute.OwnerAcceptedAt
                    };
                    var deadline = DisputeFollowUpRules.Deadline(item, responseHours, settlementHours);
                    if (deadline is null || deadline.Value.DueAt > now) continue;
                    var booking = await db.Bookings.AsNoTracking().SingleOrDefaultAsync(b => b.Id == dispute.BookingId, ct);
                    if (booking is null) continue;
                    var admins = await (from ur in db.UserRoles.AsNoTracking()
                        join role in db.Roles.AsNoTracking() on ur.RoleId equals role.Id
                        join user in db.Users.AsNoTracking() on ur.UserId equals user.Id
                        where role.Name == "Admin" && user.Status == "Active"
                        select ur.UserId).Distinct().ToListAsync(ct);
                    var oldStatus = dispute.Status;
                    await using var transaction = await db.Database.BeginTransactionAsync(ct);
                    if (DisputeHandlingRules.CanAutomaticallyEscalate(dispute))
                    {
                        dispute.AdminManaged = true;
                        dispute.EscalatedAt = now;
                        // Keep payment confirmations available after a recorded proposal times out.
                        if (dispute.Status == "DecisionIssued") dispute.Status = "Escalated";
                        dispute.UpdatedAt = now;
                        db.AuditLogs.Add(new AuditLog {
                            ActorRole = "System", Action = "DisputeResponseOverdue", EntityType = "Dispute", EntityId = dispute.Id,
                            OldValue = JsonSerializer.Serialize(new { status = oldStatus }),
                            NewValue = JsonSerializer.Serialize(new { status = dispute.Status, deadline.Value.Stage, deadline.Value.DueAt, dispute.AdminManaged }),
                            CreatedAt = now
                        });
                        await db.SaveChangesAsync(ct);
                    }
                    var handlers = admins.AsEnumerable();
                    if (dispute.AssignedStaffId is long assignedStaff && await db.Users.AnyAsync(user => user.Id == assignedStaff && user.Status == "Active", ct))
                        handlers = handlers.Append(assignedStaff);
                    foreach (var userId in handlers.Append(booking.CustomerId).Append(booking.OwnerId).Where(u => u > 0).Distinct())
                        await notifications.CreateAsync(new CreateNotificationRequest {
                            UserId = userId, Type = "Dispute",
                            Title = "Tranh chấp quá hạn cần xử lý",
                            Body = DisputeHandlingRules.IsAdminManaged(dispute)
                                ? $"{booking.BookingCode}: Hồ sơ #{id} quá hạn phản hồi/quyết toán, Admin cần theo dõi. Không tự chấp nhận kết quả hoặc ghi đã thanh toán."
                                : $"{booking.BookingCode}: Hồ sơ #{id} quá hạn phản hồi. Nhân viên phụ trách cần tiếp tục đối chiếu và ghi nhận phương án; hồ sơ chưa được chuyển Admin.",
                            Channel = "InApp",
                            DataJson = JsonSerializer.Serialize(new { disputeId = id, bookingId = booking.Id, stage = deadline.Value.Stage, dueAt = deadline.Value.DueAt,
                                targetPath = $"/{(userId == booking.CustomerId ? "customer" : userId == booking.OwnerId ? "owner" : admins.Contains(userId) ? "admin" : "staff")}/disputes?disputeId={id}" }),
                            DeduplicationKey = $"dispute:overdue:{id}:{deadline.Value.Stage}:{deadline.Value.DueAt.Ticks}:{now:yyyyMMdd}:{userId}"
                        }, ct);
                    await transaction.CommitAsync(ct);
                }
                catch (DbUpdateConcurrencyException)
                { logger.LogInformation("Tranh chấp {DisputeId} vừa được cập nhật; bỏ qua cảnh báo cũ.", id); db.ChangeTracker.Clear(); }
            }
            after = ids[^1];
        }
    }
}
