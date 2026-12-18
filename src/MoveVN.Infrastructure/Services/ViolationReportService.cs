using System.Data;
using System.Text.Json;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Logging;
using MoveVN.Application.Common.Interfaces;
using MoveVN.Application.Common.Models;
using MoveVN.Application.Modules.Auth.Interfaces;
using MoveVN.Application.Modules.Bookings.Services;
using MoveVN.Application.Modules.Chats.Interfaces;
using MoveVN.Application.Modules.Notifications.DTOs;
using MoveVN.Application.Modules.ViolationReports;
using MoveVN.Domain.Entities;
using MoveVN.Infrastructure.Persistence;
using Npgsql;

namespace MoveVN.Infrastructure.Services;

public sealed partial class ViolationReportService(AppDbContext db, IRefreshTokenService tokens, ICloudinaryService images,
    INotificationRealtimeDispatcher? realtime = null, ILogger<ViolationReportService>? logger = null,
    IChatRepository? chats = null, IChatImageStorage? chatImages = null)
    : IViolationReportService
{
    private readonly List<Notification> pendingNotifications = [];
    private async Task<string[]> Roles(long actor, CancellationToken ct)
    {
        if (!await db.Users.AnyAsync(x => x.Id == actor && x.Status == "Active", ct))
            throw new ViolationException(403, "Tài khoản không hoạt động.");
        return await (from ur in db.UserRoles join r in db.Roles on ur.RoleId equals r.Id
                      where ur.UserId == actor select r.Name).ToArrayAsync(ct);
    }
    private static bool IsStaff(string[] roles) => roles.Intersect(["Staff", "Admin"]).Any();

    public async Task<PagedResult<ViolationListItem>> ListAsync(long actor, bool staff, ViolationQuery q, CancellationToken ct)
    {
        var roles = await Roles(actor, ct);
        if (staff && !IsStaff(roles)) throw new ViolationException(403, "Không có quyền xem hàng đợi.");
        var query = db.ViolationReports.AsNoTracking().AsQueryable();
        if (!staff) query = query.Where(x => x.ReporterId == actor);
        if (q.Status is { Length: > 0 })
        {
            if (!ViolationRules.Statuses.Contains(q.Status)) throw new ViolationException(400, "Trạng thái không hợp lệ.");
            query = query.Where(x => x.Status == q.Status);
        }
        if (q.TargetType is { Length: > 0 })
        {
            if (!ViolationRules.Types.Contains(q.TargetType)) throw new ViolationException(400, "Đối tượng không hợp lệ.");
            query = query.Where(x => x.TargetType == q.TargetType);
        }
        if (staff && q.Mine) query = query.Where(x => x.AssignedTo == actor);
        if (staff && q.Unassigned) query = query.Where(x => x.AssignedTo == null && x.Status == "Open");
        if (staff && q.PendingAppeal) query = query.Where(x => x.AppealPending);
        if (!string.IsNullOrWhiteSpace(q.Keyword))
        {
            var keyword = q.Keyword.Trim().ToLowerInvariant();
            if (keyword.Length > 100) throw new ViolationException(400, "Từ khóa tối đa 100 ký tự.");
            query = query.Where(x => x.TargetLabel.ToLower().Contains(keyword));
        }
        var page = Math.Clamp(q.Page, 1, 100000); var size = Math.Clamp(q.PageSize, 1, 50);
        var total = await query.CountAsync(ct);
        var rows = await query.OrderByDescending(x => x.CreatedAt).ThenBy(x => x.Id)
            .Skip((page - 1) * size).Take(size).ToListAsync(ct);
        var ids = rows.Where(x => x.AssignedTo != null).Select(x => x.AssignedTo!.Value).Distinct().ToArray();
        var names = staff ? await db.Users.Where(x => ids.Contains(x.Id)).ToDictionaryAsync(x => x.Id, x => x.FullName, ct) : [];
        return new() { Page = page, PageSize = size, TotalCount = total, Items = rows.Select(x => new ViolationListItem(
            x.Id, x.TargetType, x.TargetId, x.TargetLabel, x.Reason, x.Status, staff ? x.AssignedTo : null,
            x.AssignedTo is {} assignee ? names.GetValueOrDefault(assignee) : null, x.CreatedAt, x.UpdatedAt,
            staff && x.AppealPending)).ToList() };
    }

    public async Task<ViolationDetail> GetAsync(Guid id, long actor, bool staff, CancellationToken ct)
    {
        var roles = await Roles(actor, ct);
        if (staff && !IsStaff(roles)) throw new ViolationException(403, "Không có quyền xem hồ sơ.");
        var report = await db.ViolationReports.AsNoTracking().SingleOrDefaultAsync(x => x.Id == id && (staff || x.ReporterId == actor), ct)
            ?? throw new ViolationException(404, "Không tìm thấy báo cáo.");
        var history = await db.ViolationReportEvents.AsNoTracking().Where(x => x.ReportId == id && (staff || !x.Internal))
            .OrderBy(x => x.CreatedAt).ThenBy(x => x.Id).ToListAsync(ct);
        var ids = history.Select(x => x.ActorId).Append(report.ReporterId).Append(report.AssignedTo ?? 0).Distinct().ToArray();
        var names = await db.Users.Where(x => ids.Contains(x.Id)).ToDictionaryAsync(x => x.Id, x => x.FullName, ct);
        var actions = new List<string>();
        var canReview = staff && !await Conflict(report, actor, ct);
        if (canReview)
        {
            if (report.Status == "Open") actions.Add("Claim");
            if (report.Status == "InReview" && roles.Contains("Admin") && report.AssignedTo != actor) actions.Add("Takeover");
            if (report.Status == "InReview" && report.AssignedTo == actor)
            {
                actions.AddRange(["Note", "Release", "Reject", "ConfirmViolation"]);
                if (report.TargetType == "Vehicle") actions.Add("HideVehicle");
                if (report.TargetType == "User")
                {
                    actions.Add("WarnUser");
                    if (roles.Contains("Admin")) actions.Add("SuspendAccount");
                }
            }
            if (roles.Contains("Admin") && report.Status is "Resolved" or "Rejected") actions.Add("Reopen");
            if (roles.Contains("Admin") && report.TargetType == "Vehicle"
                && await db.Vehicles.AnyAsync(x => x.Id == report.TargetId && x.ModerationHoldReportId == report.Id, ct))
            {
                actions.Add("LiftVehicleRestriction");
                if (ReadAppeal(report) is { Status: "Pending" }) actions.Add("UpholdVehicleRestriction");
            }
        }
        return new(report.Id, report.ReporterId, staff ? names.GetValueOrDefault(report.ReporterId) : null,
            report.TargetType, report.TargetId, report.TargetLabel, staff ? report.TargetSnapshot : null, report.Reason,
            report.Description, JsonSerializer.Deserialize<List<string>>(report.EvidenceJson) ?? [], report.Status,
            staff ? report.AssignedTo : null, staff && report.AssignedTo is {} assigned ? names.GetValueOrDefault(assigned) : null,
            report.Decision, report.Resolution, report.CreatedAt, report.UpdatedAt, report.ClosedAt, report.Version,
            actions.ToArray(), history.Select(x => new ViolationEventDto(x.Id, x.Action, x.Note, x.Internal,
                staff || x.ActorId == actor ? names.GetValueOrDefault(x.ActorId, "Người dùng") : "Bộ phận kiểm duyệt", x.CreatedAt)).ToList(),
            canReview ? ReadAppeal(report) : null, canReview ? ReadChatEvidence(report) : null);
    }

    public Task<ViolationDetail> CreateAsync(long actor, CreateViolationRequest req, CancellationToken ct)
        => CreateAsync(actor, req, null, ct);

    private async Task<ViolationDetail> CreateAsync(long actor, CreateViolationRequest req, ChatViolationEvidence? chat, CancellationToken ct)
    {
        var roles = await Roles(actor, ct);
        if (!roles.Intersect(["Customer", "Owner"]).Any() || IsStaff(roles))
            throw new ViolationException(403, "Chỉ khách hàng và chủ xe được gửi báo cáo tại đây.");
        if (!ViolationRules.Types.Contains(req.TargetType) || req.TargetId <= 0)
            throw new ViolationException(400, "Đối tượng không hợp lệ.");
        if (!ViolationRules.Reasons.Any(x => x.Code == req.Reason && x.TargetTypes.Contains(req.TargetType)))
            throw new ViolationException(400, "Lý do không phù hợp với đối tượng.");
        var description = ViolationRules.Text(req.Description, 20, 4000, "Mô tả");
        var evidence = ViolationRules.Evidence(req.EvidenceUrls);
        var (label, snapshot) = await ValidateTarget(actor, req.TargetType, req.TargetId, ct);
        if (chat is null && await db.ViolationReports.AnyAsync(x => x.ReporterId == actor && x.ChatMessageId == null && x.TargetType == req.TargetType
            && x.TargetId == req.TargetId && (x.Status == "Open" || x.Status == "InReview"), ct))
            throw new ViolationException(409, "Bạn đã có báo cáo đang xử lý cho đối tượng này. Hãy theo dõi báo cáo đã gửi.");
        // Bound repeated submissions without treating report volume as proof of guilt.
        var since = DateTime.UtcNow.AddDays(-1);
        if (await db.ViolationReports.CountAsync(x => x.ReporterId == actor && x.CreatedAt >= since, ct) >= 10)
            throw new ViolationException(429, "Bạn đã gửi 10 báo cáo trong 24 giờ. Vui lòng thử lại sau.");
        var report = new ViolationReport { ReporterId = actor, TargetType = req.TargetType, TargetId = req.TargetId,
            TargetLabel = label, TargetSnapshot = snapshot, Reason = req.Reason, Description = description,
            EvidenceJson = JsonSerializer.Serialize(evidence), ChatMessageId = chat?.MessageId,
            ChatEvidenceJson = chat is null ? null : JsonSerializer.Serialize(chat) };
        db.ViolationReports.Add(report);
        Event(report, actor, "Submitted", "Đã tiếp nhận báo cáo. Chưa có kết luận vi phạm.");
        var reviewers = await (from ur in db.UserRoles join role in db.Roles on ur.RoleId equals role.Id
                               join user in db.Users on ur.UserId equals user.Id
                               where (role.Name == "Admin" || role.Name == "Staff") && user.Status == "Active"
                               select user.Id).Distinct().ToListAsync(ct);
        foreach (var reviewer in reviewers)
            Notify(reviewer, "Báo cáo vi phạm mới", $"Cần xác minh: {label}.", "/moderation/violations/" + report.Id);
        try { await db.SaveChangesAsync(ct); }
        catch (DbUpdateException ex) when (ex.InnerException is PostgresException { SqlState: PostgresErrorCodes.UniqueViolation })
        { throw new ViolationException(409, "Báo cáo đang xử lý đã tồn tại."); }
        await Publish(ct);
        return await GetAsync(report.Id, actor, false, ct);
    }

    private async Task<(string Label, string Snapshot)> ValidateTarget(long actor, string type, long id, CancellationToken ct)
    {
        if (type == "User")
        {
            var user = await db.Users.AsNoTracking().SingleOrDefaultAsync(x => x.Id == id && x.Status != "Deleted", ct)
                ?? throw new ViolationException(404, "Tài khoản không tồn tại.");
            if (id == actor || await ProtectedUser(id, ct)) throw new ViolationException(400, "Không thể báo cáo tài khoản này.");
            return (user.FullName, JsonSerializer.Serialize(new { user.Id, user.FullName, user.Status }));
        }
        if (type == "Vehicle")
        {
            var vehicle = await db.Vehicles.AsNoTracking().SingleOrDefaultAsync(x => x.Id == id && x.Status == VehicleStatus.Approved, ct)
                ?? throw new ViolationException(404, "Tin xe không còn công khai. Nếu đã đặt xe, hãy báo cáo từ booking.");
            if (vehicle.OwnerId == actor) throw new ViolationException(400, "Không thể báo cáo xe của chính mình.");
            return ($"Xe #{id} · {vehicle.LicensePlate}", JsonSerializer.Serialize(new { vehicle.Id, vehicle.OwnerId, vehicle.LicensePlate, vehicle.Status, vehicle.Description }));
        }
        var booking = await db.Bookings.AsNoTracking().SingleOrDefaultAsync(x => x.Id == id && (x.CustomerId == actor || x.OwnerId == actor), ct)
            ?? throw new ViolationException(404, "Bạn chỉ được báo cáo booking mình tham gia.");
        return (booking.BookingCode, JsonSerializer.Serialize(new { booking.Id, booking.BookingCode, booking.VehicleId,
            booking.CustomerId, booking.OwnerId, booking.Status, booking.StartDate, booking.EndDate }));
    }

    private Task<bool> ProtectedUser(long id, CancellationToken ct) =>
        (from ur in db.UserRoles join r in db.Roles on ur.RoleId equals r.Id
         where ur.UserId == id && (r.Name == "Staff" || r.Name == "Admin") select ur).AnyAsync(ct);

    private async Task<bool> Conflict(ViolationReport report, long actor, CancellationToken ct)
    {
        if (report.ReporterId == actor) return true;
        if (report.TargetType == "User") return report.TargetId == actor;
        if (report.TargetType == "Vehicle") return await db.Vehicles.AnyAsync(x => x.Id == report.TargetId && x.OwnerId == actor, ct);
        return await db.Bookings.AnyAsync(x => x.Id == report.TargetId && (x.OwnerId == actor || x.CustomerId == actor), ct);
    }

    public async Task<ViolationDetail> ChangeAsync(Guid id, long actor, ChangeViolationRequest req, CancellationToken ct)
    {
        var roles = await Roles(actor, ct);
        if (!IsStaff(roles)) throw new ViolationException(403, "Chỉ nhân viên kiểm duyệt được xử lý báo cáo.");
        // Serializable protects target state and assignment as well as this report's version.
        await using var tx = db.Database.IsRelational()
            ? await db.Database.BeginTransactionAsync(IsolationLevel.Serializable, ct) : null;
        try
        {
            var report = await db.ViolationReports.SingleOrDefaultAsync(x => x.Id == id, ct)
                ?? throw new ViolationException(404, "Không tìm thấy báo cáo.");
            if (req.Version != report.Version) throw new ViolationException(409, "Hồ sơ đã thay đổi. Vui lòng tải lại trước khi xử lý.");
            if (await Conflict(report, actor, ct)) throw new ViolationException(403, "Không được tự xử lý báo cáo có liên quan đến mình.");
            var allowed = (await GetAsync(id, actor, true, ct)).AllowedActions;
            if (!allowed.Contains(req.Action)) throw new ViolationException(409, "Thao tác không hợp lệ hoặc bạn chưa nhận xử lý hồ sơ.");
            var internalNote = req.Note?.Trim() ?? "";
            if (internalNote.Length > 4000) throw new ViolationException(400, "Ghi chú tối đa 4000 ký tự.");
            if (req.Action is "Takeover" or "Reopen" or "Note") internalNote = ViolationRules.Text(internalNote, 10, 4000, "Lý do / ghi chú");
            if (req.Action is "Claim" or "Takeover")
            {
                report.AssignedTo = actor; report.Status = "InReview";
                Event(report, actor, req.Action, "Nhân viên đã nhận xử lý báo cáo.");
            }
            else if (req.Action == "Release")
            {
                report.AssignedTo = null; report.Status = "Open";
                Event(report, actor, req.Action, "Hồ sơ được trả về hàng đợi.");
            }
            else if (req.Action is "LiftVehicleRestriction" or "UpholdVehicleRestriction")
            {
                var explanation = ViolationRules.Text(req.Resolution, 20, 2000, "Kết luận gửi chủ xe");
                var vehicle = await db.Vehicles.SingleOrDefaultAsync(x => x.Id == report.TargetId && x.ModerationHoldReportId == report.Id, ct)
                    ?? throw new ViolationException(409, "Biện pháp hạn chế đã thay đổi. Vui lòng tải lại.");
                var lift = req.Action == "LiftVehicleRestriction";
                if (lift)
                {
                    vehicle.ModerationHoldReportId = null;
                    if (vehicle.RejectionReason?.StartsWith("Tin xe bị ẩn do vi phạm:", StringComparison.Ordinal) == true)
                        vehicle.RejectionReason = null;
                }
                if (ReadAppeal(report) is { Status: "Pending" } appeal)
                {
                    report.AppealPending = false;
                    report.AppealJson = JsonSerializer.Serialize(appeal with
                    {
                        Status = lift ? "Accepted" : "Declined",
                        DecidedAt = DateTime.UtcNow,
                        Resolution = explanation
                    });
                }
                Event(report, actor, req.Action, explanation, internalOnly: true);
                Notify(vehicle.OwnerId, lift ? "Đã gỡ hạn chế do vi phạm" : "Giữ nguyên hạn chế sau khi xem xét",
                    lift ? explanation + " Tin xe chưa được tự động mở lại." : explanation, "/owner/vehicles/" + vehicle.Id);
            }
            else if (req.Action == "Reopen")
            {
                // Opening a second active report by the same reporter is prevented by the filtered unique index.
                if (report.ChatMessageId is null && await db.ViolationReports.AnyAsync(x => x.Id != id && x.ReporterId == report.ReporterId
                    && x.ChatMessageId == null && x.TargetType == report.TargetType && x.TargetId == report.TargetId
                    && (x.Status == "Open" || x.Status == "InReview"), ct))
                    throw new ViolationException(409, "Đã có hồ sơ khác đang xử lý đối tượng này.");
                report.Status = "Open"; report.AssignedTo = null; report.ClosedAt = null;
                report.Decision = null; report.Resolution = null;
                Event(report, actor, req.Action, "Báo cáo được mở lại để xác minh. Biện pháp đã áp dụng trước đó vẫn giữ nguyên.");
            }
            else if (req.Action != "Note")
            {
                var resolution = ViolationRules.Text(req.Resolution, 20, 2000, "Kết luận gửi người báo cáo");
                if (req.Action == "HideVehicle")
                {
                    var vehicle = await db.Vehicles.SingleOrDefaultAsync(x => x.Id == report.TargetId, ct)
                        ?? throw new ViolationException(409, "Xe không còn tồn tại. Hãy dùng kết luận xác nhận vi phạm.");
                    if (vehicle.Status != VehicleStatus.Approved) throw new ViolationException(409, "Xe không còn ở trạng thái công khai. Hãy tải lại và chọn kết luận phù hợp.");
                    vehicle.Status = VehicleStatus.Hidden;
                    vehicle.ModerationHoldReportId = report.Id;
                    vehicle.RejectionReason = $"Tin xe bị ẩn do vi phạm: {resolution}";
                    Event(report, actor, "VehicleHidden", $"Xe #{vehicle.Id}: Approved → Hidden.", true);
                    Notify(vehicle.OwnerId, "Tin xe bị ẩn do vi phạm", resolution, "/owner/vehicles/" + vehicle.Id);
                    var affected = await BookingModerationNotifications.AffectedVehicleBookings(db.Bookings, vehicle.Id).ToListAsync(ct);
                    foreach (var booking in affected)
                    {
                        var request = BookingModerationNotifications.ForRestriction(booking, BookingRestriction.Vehicle, "customer");
                        if (!await db.Notifications.AnyAsync(n => n.UserId == request.UserId
                            && n.DeduplicationKey == request.DeduplicationKey, ct))
                        {
                            var notification = new Notification
                            {
                                UserId = request.UserId, Type = request.Type, Title = request.Title, Body = request.Body,
                                Channel = request.Channel, DataJson = request.DataJson, SentAt = DateTime.UtcNow,
                                DeduplicationKey = request.DeduplicationKey
                            };
                            db.Notifications.Add(notification);
                            pendingNotifications.Add(notification);
                        }
                    }
                }
                if (req.Action is "WarnUser" or "SuspendAccount")
                {
                    var user = await db.Users.SingleOrDefaultAsync(x => x.Id == report.TargetId, ct)
                        ?? throw new ViolationException(409, "Tài khoản không còn tồn tại.");
                    if (await ProtectedUser(user.Id, ct)) throw new ViolationException(403, "Không xử lý tài khoản quản trị / nhân viên tại luồng này.");
                    if (req.Action == "SuspendAccount")
                    {
                        if (user.Status != "Active") throw new ViolationException(409, "Chỉ khóa tài khoản đang hoạt động. Hãy tải lại và chọn kết luận phù hợp.");
                        user.Status = "Suspended"; user.UpdatedAt = DateTime.UtcNow;
                        await tokens.RevokeAllByUserIdAsync(user.Id, ct);
                        Event(report, actor, "AccountSuspended", $"Tài khoản #{user.Id}: Active → Suspended. Thu hồi phiên đăng nhập.", true);
                    }
                    Notify(user.Id, req.Action == "WarnUser" ? "Cảnh báo vi phạm" : "Tài khoản bị tạm khóa", resolution, "/account");
                }
                report.Status = req.Action == "Reject" ? "Rejected" : "Resolved";
                report.Decision = req.Action; report.Resolution = resolution; report.ClosedAt = DateTime.UtcNow;
                Event(report, actor, req.Action, resolution);
                Notify(report.ReporterId, "Đã có kết quả báo cáo vi phạm", resolution, "/my-violations/" + report.Id);
            }
            if (internalNote.Length > 0) Event(report, actor, "InternalNote", internalNote, true);
            report.UpdatedAt = DateTime.UtcNow; report.Version = Guid.NewGuid();
            await db.SaveChangesAsync(ct);
            if (tx is not null) await tx.CommitAsync(ct);
        }
        catch (DbUpdateConcurrencyException) { throw new ViolationException(409, "Hồ sơ đã thay đổi. Vui lòng tải lại."); }
        catch (Exception ex) when (ex is PostgresException { SqlState: "40001" or "40P01" }
            || ex is DbUpdateException { InnerException: PostgresException { SqlState: "40001" or "40P01" or "23505" } })
        { throw new ViolationException(409, "Hồ sơ đang được cập nhật bởi người khác. Vui lòng tải lại."); }
        await Publish(ct);
        return await GetAsync(id, actor, true, ct);
    }

    private void Event(ViolationReport report, long actor, string action, string note, bool internalOnly = false) =>
        db.ViolationReportEvents.Add(new() { ReportId = report.Id, ActorId = actor, Action = action, Note = note, Internal = internalOnly });
    private void Notify(long user, string title, string body, string path)
    {
        var notification = new Notification { UserId = user, Type = "ViolationReport", Title = title, Body = body,
            Channel = "InApp", SentAt = DateTime.UtcNow, DataJson = JsonSerializer.Serialize(new { targetPath = path }) };
        db.Notifications.Add(notification); pendingNotifications.Add(notification);
    }
    private async Task Publish(CancellationToken ct)
    {
        if (realtime is null) return;
        foreach (var n in pendingNotifications)
        {
            try
            {
                var count = await db.Notifications.CountAsync(x => x.UserId == n.UserId && !x.IsRead && (x.Channel == "InApp" || x.Channel == "Both"), ct);
                await realtime.SendCreatedAsync(n.UserId, new NotificationResponse { Id = n.Id, Type = n.Type, Category = MoveVN.Application.Modules.Notifications.NotificationCategories.Resolve(n),
                    Title = n.Title, Body = n.Body, DataJson = n.DataJson, Channel = n.Channel, SentAt = n.SentAt, CreatedAt = n.CreatedAt }, count, ct);
            }
            catch (Exception ex) { logger?.LogWarning(ex, "Violation notification {NotificationId} is persisted; realtime delivery failed", n.Id); }
        }
        pendingNotifications.Clear();
    }

    public async Task<string> UploadAsync(long actor, Stream stream, string fileName, CancellationToken ct)
    {
        var roles = await Roles(actor, ct);
        if (IsStaff(roles) || !roles.Intersect(["Customer", "Owner"]).Any()) throw new ViolationException(403, "Không có quyền tải bằng chứng.");
        var image = await images.UploadAsync(stream, fileName, $"movevn/violations/{actor}", ct);
        return ViolationRules.Evidence([image.Url]).Single();
    }
}
