using Microsoft.EntityFrameworkCore;
using MoveVN.Application.Common.Models;
using MoveVN.Application.Modules.SupportQuality;
using MoveVN.Domain.Entities;
using MoveVN.Infrastructure.Persistence;

namespace MoveVN.Infrastructure.Services.SupportQuality;

public sealed class SupportQualityService(AppDbContext db, ISupportQualityTracker tracker, TimeProvider clock) : ISupportQualityService
{
    private DateTime Now => clock.GetUtcNow().UtcDateTime;
    public async Task<IReadOnlyList<SupportSlaPolicy>> PoliciesAsync(CancellationToken ct)
        => await db.SupportSlaPolicies.AsNoTracking().OrderBy(x => x.ResponseMinutes).ToListAsync(ct);
    public async Task<SupportSlaPolicy> SavePolicyAsync(long adminId, string priority, SaveSlaPolicyRequest request, CancellationToken ct)
    {
        if (!SupportQualityRules.Priorities.Contains(priority) || request.ResponseMinutes is < 1 or > 43200
            || request.ResolutionMinutes < request.ResponseMinutes || request.ResolutionMinutes > 43200
            || request.WarningMinutes < 1 || request.WarningMinutes > request.ResponseMinutes)
            throw new SupportQualityException(400, "Hạn phản hồi từ 1–43.200 phút; hạn xử lý không ngắn hơn hạn phản hồi; thời gian nhắc từ 1 phút đến hạn phản hồi.");
        var policy = await db.SupportSlaPolicies.SingleOrDefaultAsync(x => x.Priority == priority, ct)
            ?? throw new SupportQualityException(404, "Không tìm thấy cấu hình mức ưu tiên.");
        if (policy.Version != request.Version) throw new SupportQualityException(409, "Cấu hình đã được người khác sửa. Hãy tải lại trước khi lưu.");
        // Enabling again starts a new enrollment window; disabled-period tickets stay untracked.
        if (!policy.Enabled && request.Enabled) policy.ActivatedAt = Now;
        policy.Enabled = request.Enabled; policy.ResponseMinutes = request.ResponseMinutes;
        policy.ResolutionMinutes = request.ResolutionMinutes; policy.WarningMinutes = request.WarningMinutes;
        policy.UpdatedAt = Now; policy.UpdatedBy = adminId; policy.Version = Guid.NewGuid();
        try { await db.SaveChangesAsync(ct); }
        catch (DbUpdateConcurrencyException) { throw new SupportQualityException(409, "Cấu hình đã thay đổi. Hãy tải lại trước khi lưu."); }
        return policy;
    }
    public async Task<TicketQualityDto> TicketAsync(long id, long userId, bool staff, CancellationToken ct)
    {
        var ticket = await db.SupportTickets.AsNoTracking().SingleOrDefaultAsync(x => x.Id == id && (staff || x.UserId == userId), ct)
            ?? throw new SupportQualityException(404, "Không tìm thấy ticket hoặc bạn không có quyền truy cập.");
        var cycles = await db.SupportSlaCycles.AsNoTracking().Where(x => x.TicketId == id).OrderByDescending(x => x.Number).ToListAsync(ct);
        var feedback = await db.SupportTicketFeedback.AsNoTracking().Where(x => x.TicketId == id).OrderByDescending(x => x.CreatedAt)
            .Select(x => new SupportFeedbackDto(x.Id, x.CycleNumber, x.Rating, x.Comment, x.CreatedAt)).ToListAsync(ct);
        var number = cycles.FirstOrDefault()?.Number ?? 0;
        return new(id, Now, cycles.Count > 0, ticket.UserId == userId && SupportQualityRules.Closed(ticket.Status)
            && !feedback.Any(x => x.CycleNumber == number), cycles.Select(x => SupportQualityRules.Map(x, Now)).ToList(), feedback);
    }
    public async Task<SupportFeedbackDto> RateAsync(long id, long userId, TicketFeedbackRequest request, CancellationToken ct)
    {
        var comment = request.Comment?.Trim() ?? "";
        if (request.Rating is < 1 or > 5 || comment.Length > 1000)
            throw new SupportQualityException(400, "Chọn từ 1 đến 5 sao; nhận xét tối đa 1.000 ký tự.");
        await using var lease = await tracker.BeginAsync(id, ct);
        var ticket = await db.SupportTickets.AsNoTracking().SingleOrDefaultAsync(x => x.Id == id && x.UserId == userId, ct)
            ?? throw new SupportQualityException(404, "Không tìm thấy ticket của bạn.");
        if (!SupportQualityRules.Closed(ticket.Status)) throw new SupportQualityException(409, "Chỉ có thể đánh giá sau khi ticket được giải quyết hoặc đóng.");
        var cycle = await db.SupportSlaCycles.AsNoTracking().Where(x => x.TicketId == id).OrderByDescending(x => x.Number).FirstOrDefaultAsync(ct);
        var number = cycle?.Number ?? 0;
        if (await db.SupportTicketFeedback.AnyAsync(x => x.TicketId == id && x.CycleNumber == number, ct))
            throw new SupportQualityException(409, "Bạn đã đánh giá đợt xử lý này.");
        var feedback = new SupportTicketFeedback { TicketId = id, CycleNumber = number, UserId = userId,
            StaffId = cycle?.ResolvedBy ?? ticket.AssignedStaffId, Rating = request.Rating, Comment = comment, CreatedAt = Now };
        db.SupportTicketFeedback.Add(feedback);
        await db.SaveChangesAsync(ct); await lease.CommitAsync(ct);
        return new(feedback.Id, number, feedback.Rating, feedback.Comment, feedback.CreatedAt);
    }
    internal sealed class Row
    {
        public SupportSlaCycle Cycle { get; set; } = null!;
        public SupportTicket Ticket { get; set; } = null!;
        public string CustomerName { get; set; } = "";
        public string? StaffName { get; set; }
    }
    private IQueryable<Row> Rows() => from cycle in db.SupportSlaCycles.AsNoTracking()
        join ticket in db.SupportTickets.AsNoTracking() on cycle.TicketId equals ticket.Id
        join customer in db.Users.AsNoTracking() on ticket.UserId equals customer.Id
        join staff in db.Users.AsNoTracking() on ticket.AssignedStaffId equals staff.Id into staffJoin
        from staff in staffJoin.DefaultIfEmpty()
        select new Row { Cycle = cycle, Ticket = ticket, CustomerName = customer.FullName, StaffName = staff == null ? null : staff.FullName };

    private static void Validate(QualityQuery q)
    {
        if (q.FromDate == DateOnly.MinValue || q.FromDate == DateOnly.MaxValue
            || q.ToDate == DateOnly.MinValue || q.ToDate == DateOnly.MaxValue)
            throw new SupportQualityException(400, "Ngày thống kê nằm ngoài khoảng hỗ trợ.");
        if (q.Page < 1 || q.Page > 100000 || q.PageSize < 1 || q.PageSize > 50 || q.Keyword?.Length > 100
            || q.Priority is not null && !SupportQualityRules.Priorities.Contains(q.Priority)
            || q.StaffId <= 0 || q.Unassigned && q.StaffId is not null
            || q.State is not null && q.State is not ("Pending" or "DueSoon" or "Overdue" or "Resolved"))
            throw new SupportQualityException(400, "Bộ lọc hoặc phân trang không hợp lệ.");
        if (q.FromDate is not null && q.ToDate is not null && (q.ToDate < q.FromDate || q.ToDate.Value.DayNumber - q.FromDate.Value.DayNumber > 365))
            throw new SupportQualityException(400, "Khoảng thống kê tối đa 366 ngày và ngày kết thúc không trước ngày bắt đầu.");
    }
    private static DateTime StartUtc(DateOnly day) => DateTime.SpecifyKind(day.ToDateTime(TimeOnly.MinValue).AddHours(-7), DateTimeKind.Utc);
    private IQueryable<Row> Filter(IQueryable<Row> rows, QualityQuery q)
    {
        if (!string.IsNullOrWhiteSpace(q.Keyword)) { var keyword = q.Keyword.Trim().ToLowerInvariant(); rows = rows.Where(x => x.Ticket.TicketNumber.ToLower().Contains(keyword) || x.Ticket.Subject.ToLower().Contains(keyword) || x.CustomerName.ToLower().Contains(keyword)); }
        if (q.Priority is not null) rows = rows.Where(x => x.Cycle.Priority == q.Priority);
        if (q.FromDate is not null) { var start = StartUtc(q.FromDate.Value); rows = rows.Where(x => x.Cycle.StartedAt >= start); }
        if (q.ToDate is not null) { var end = StartUtc(q.ToDate.Value.AddDays(1)); rows = rows.Where(x => x.Cycle.StartedAt < end); }
        return rows;
    }
    public async Task<PagedResult<QualityQueueItem>> QueueAsync(long userId, bool admin, QualityQuery q, CancellationToken ct)
    {
        Validate(q); var now = Now;
        var rows = Filter(Rows().Where(x => !db.SupportSlaCycles.Any(other => other.TicketId == x.Cycle.TicketId && other.Number > x.Cycle.Number)), q);
        if (!admin) rows = rows.Where(x => x.Ticket.AssignedStaffId == userId);
        else if (q.StaffId is not null) rows = rows.Where(x => x.Ticket.AssignedStaffId == q.StaffId);
        if (admin && q.Unassigned) rows = rows.Where(x => x.Ticket.AssignedStaffId == null);
        if (q.State == "Resolved") rows = rows.Where(x => x.Cycle.ResolvedAt != null);
        else
        {
            rows = rows.Where(x => x.Cycle.ResolvedAt == null);
            if (q.State == "Overdue") rows = rows.Where(x => x.Cycle.ResolutionDueAt < now || x.Cycle.FirstResponseAt == null && x.Cycle.ResponseDueAt < now);
            if (q.State == "DueSoon") rows = rows.Where(x => x.Cycle.ResolutionDueAt >= now && (x.Cycle.FirstResponseAt != null || x.Cycle.ResponseDueAt >= now)
                && (x.Cycle.ResolutionDueAt.AddMinutes(-x.Cycle.WarningMinutes) <= now || x.Cycle.FirstResponseAt == null && x.Cycle.ResponseDueAt.AddMinutes(-x.Cycle.WarningMinutes) <= now));
            if (q.State == "Pending") rows = rows.Where(x => x.Cycle.ResolutionDueAt.AddMinutes(-x.Cycle.WarningMinutes) > now && (x.Cycle.FirstResponseAt != null || x.Cycle.ResponseDueAt.AddMinutes(-x.Cycle.WarningMinutes) > now));
        }
        var count = await rows.CountAsync(ct);
        var items = await rows.OrderBy(x => x.Cycle.FirstResponseAt == null && x.Cycle.ResponseDueAt < x.Cycle.ResolutionDueAt ? x.Cycle.ResponseDueAt : x.Cycle.ResolutionDueAt)
            .ThenBy(x => x.Ticket.Id).Skip((q.Page - 1) * q.PageSize).Take(q.PageSize).ToListAsync(ct);
        return new() { Page = q.Page, PageSize = q.PageSize, TotalCount = count,
            Items = items.Select(x => new QualityQueueItem(x.Ticket.Id, x.Ticket.TicketNumber, x.Ticket.Subject,
                x.CustomerName, x.Ticket.Status, x.Ticket.AssignedStaffId, x.StaffName, SupportQualityRules.Map(x.Cycle, now))).ToList() };
    }
    public async Task<IReadOnlyList<QualityStaffOption>> StaffAsync(long userId, bool admin, CancellationToken ct)
        => await (from user in db.Users.AsNoTracking()
            where user.Status == "Active" && (admin || user.Id == userId)
                && (from ur in db.UserRoles join role in db.Roles on ur.RoleId equals role.Id
                    where ur.UserId == user.Id && (role.Name == "Staff" || role.Name == "Admin") select ur.Id).Any()
            orderby user.FullName select new QualityStaffOption(user.Id, user.FullName)).ToListAsync(ct);

    private static double? Average(IEnumerable<double> values) { var a = values.ToArray(); return a.Length == 0 ? null : Math.Round(a.Average(), 1); }
    private static double? Percent(int yes, int total) => total == 0 ? null : Math.Round(yes * 100d / total, 1);
    public async Task<QualityReport> ReportAsync(long userId, bool admin, QualityQuery q, CancellationToken ct)
    {
        Validate(q); var now = Now; var today = DateOnly.FromDateTime(now.AddHours(7));
        var from = q.FromDate ?? today.AddDays(-29); var to = q.ToDate ?? today;
        if (to < from || to.DayNumber - from.DayNumber > 365) throw new SupportQualityException(400, "Khoảng báo cáo tối đa 366 ngày.");
        var scoped = new QualityQuery { FromDate = from, ToDate = to, Priority = q.Priority, Keyword = q.Keyword };
        var rows = Filter(Rows(), scoped);
        long? target = admin ? q.StaffId : userId;
        if (target is not null) rows = rows.Where(x => x.Ticket.AssignedStaffId == target || x.Cycle.FirstResponderId == target || x.Cycle.ResolvedBy == target);
        if (admin && q.Unassigned) rows = rows.Where(x => x.Ticket.AssignedStaffId == null);
        if (await rows.CountAsync(ct) > 50000) throw new SupportQualityException(400, "Kỳ báo cáo có trên 50.000 đợt xử lý. Hãy thu hẹp khoảng ngày hoặc mức ưu tiên.");
        var list = await rows.ToListAsync(ct);
        // Feedback joins the selected creation cohort, not the date the customer clicked a star.
        var feedbackQuery = from f in db.SupportTicketFeedback.AsNoTracking() join c in rows on new { f.TicketId, Number = f.CycleNumber } equals new { c.Cycle.TicketId, c.Cycle.Number } select f;
        if (target is not null) feedbackQuery = feedbackQuery.Where(x => x.StaffId == target);
        var feedback = await feedbackQuery.ToListAsync(ct);
        var responses = list.Where(x => target is null || x.Cycle.FirstResponderId == target || x.Cycle.FirstResponseAt == null && x.Ticket.AssignedStaffId == target).Select(x => x.Cycle).ToList();
        var resolutions = list.Where(x => target is null || x.Cycle.ResolvedBy == target || x.Cycle.ResolvedAt == null && x.Ticket.AssignedStaffId == target).Select(x => x.Cycle).ToList();
        var responseMeasured = responses.Where(x => x.FirstResponseAt != null || x.ResolvedAt != null || x.ResponseDueAt < now).ToList();
        var resolutionMeasured = resolutions.Where(x => x.ResolvedAt != null || x.ResolutionDueAt < now).ToList();
        var active = list.Where(x => x.Cycle.ResolvedAt == null).Select(x => SupportQualityRules.Map(x.Cycle, now)).ToList();
        var overdue = active.Count(x => x.ResponseState == "Overdue" || x.ResolutionState == "Overdue");
        var soon = active.Count(x => x.ResponseState != "Overdue" && x.ResolutionState != "Overdue" && (x.ResponseState == "DueSoon" || x.ResolutionState == "DueSoon"));
        var start = StartUtc(from); var end = StartUtc(to.AddDays(1));
        var untracked = db.SupportTickets.Where(x => x.CreatedAt >= start && x.CreatedAt < end && !db.SupportSlaCycles.Any(c => c.TicketId == x.Id));
        if (target is not null) untracked = untracked.Where(x => x.AssignedStaffId == target);
        if (q.Unassigned && admin) untracked = untracked.Where(x => x.AssignedStaffId == null);
        if (q.Priority is not null) untracked = untracked.Where(x => x.Priority == q.Priority);
        if (!string.IsNullOrWhiteSpace(q.Keyword)) { var keyword = q.Keyword.Trim().ToLowerInvariant(); untracked = untracked.Where(x => x.TicketNumber.ToLower().Contains(keyword) || x.Subject.ToLower().Contains(keyword)); }
        var summary = new QualitySummary(list.Count, active.Count, soon, overdue, await untracked.CountAsync(ct), responses.Count(x => x.FirstResponseAt != null), resolutions.Count(x => x.ResolvedAt != null),
            Average(responses.Where(x => x.FirstResponseAt != null).Select(x => (x.FirstResponseAt!.Value - x.StartedAt).TotalMinutes)),
            Average(resolutions.Where(x => x.ResolvedAt != null).Select(x => (x.ResolvedAt!.Value - x.StartedAt).TotalMinutes)),
            Percent(responseMeasured.Count(x => x.FirstResponseAt != null && x.FirstResponseAt <= x.ResponseDueAt), responseMeasured.Count),
            Percent(resolutionMeasured.Count(x => x.ResolvedAt != null && x.ResolvedAt <= x.ResolutionDueAt), resolutionMeasured.Count),
            feedback.Count, Average(feedback.Select(x => (double)x.Rating)));
        var ids = list.SelectMany(x => new[] { x.Ticket.AssignedStaffId, x.Cycle.FirstResponderId, x.Cycle.ResolvedBy }).Concat(feedback.Select(x => x.StaffId)).Where(x => x.HasValue).Select(x => x!.Value).Distinct().ToArray();
        var users = await db.Users.AsNoTracking().Where(x => ids.Contains(x.Id) && (target == null || x.Id == target)).OrderBy(x => x.FullName).Select(x => new { x.Id, x.FullName }).ToListAsync(ct);
        var staff = users.Select(u =>
        {
            var r = list.Where(x => x.Cycle.FirstResponderId == u.Id).Select(x => x.Cycle).ToList();
            var s = list.Where(x => x.Cycle.ResolvedBy == u.Id && x.Cycle.ResolvedAt != null).Select(x => x.Cycle).ToList();
            var f = feedback.Where(x => x.StaffId == u.Id).ToList();
            var waiting = list.Where(x => x.Ticket.AssignedStaffId == u.Id && x.Cycle.ResolvedAt == null).Select(x => x.Cycle).ToList();
            var unanswered = list.Count(x => x.Ticket.AssignedStaffId == u.Id && x.Cycle.FirstResponseAt == null && (x.Cycle.ResolvedAt != null || x.Cycle.ResponseDueAt < now));
            return new StaffQualityMetric(u.Id, u.FullName, waiting.Count, r.Count, s.Count,
                Average(r.Select(x => (x.FirstResponseAt!.Value - x.StartedAt).TotalMinutes)), Average(s.Select(x => (x.ResolvedAt!.Value - x.StartedAt).TotalMinutes)),
                Percent(r.Count(x => x.FirstResponseAt <= x.ResponseDueAt), r.Count + unanswered),
                Percent(s.Count(x => x.ResolvedAt <= x.ResolutionDueAt), s.Count + waiting.Count(x => x.ResolutionDueAt < now)), f.Count, Average(f.Select(x => (double)x.Rating)));
        }).ToList();
        var trend = Enumerable.Range(0, to.DayNumber - from.DayNumber + 1).Select(offset =>
        {
            var day = from.AddDays(offset); var lo = StartUtc(day); var hi = lo.AddDays(1);
            return new QualityTrend(day.ToString("yyyy-MM-dd"), list.Count(x => x.Cycle.StartedAt >= lo && x.Cycle.StartedAt < hi),
                list.Count(x => x.Cycle.ResolvedAt >= lo && x.Cycle.ResolvedAt < hi),
                list.Count(x => x.Cycle.ResolvedAt >= lo && x.Cycle.ResolvedAt < hi && x.Cycle.ResolvedAt > x.Cycle.ResolutionDueAt));
        }).ToList();
        return new(now, from, to, summary, staff, trend);
    }
}
