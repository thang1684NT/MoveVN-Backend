using Microsoft.EntityFrameworkCore;
using MoveVN.Application.Common.Exceptions;
using MoveVN.Application.Common;
using MoveVN.Application.Modules.Promotions.DTOs;
using MoveVN.Application.Modules.Promotions.Interfaces;
using MoveVN.Domain.Entities;

namespace MoveVN.Infrastructure.Persistence.Repositories;

public class PromotionReportReader(AppDbContext db, TimeProvider? clock = null) : IPromotionReportReader
{
    private readonly TimeProvider _clock = clock ?? TimeProvider.System;
    private static void Validate(string? value, params string[] allowed)
    {
        if (!string.IsNullOrEmpty(value) && !allowed.Contains(value))
            throw new ValidationException(["Bộ lọc báo cáo khuyến mãi không hợp lệ."]);
    }

    private static IQueryable<Promotion> FilterPrograms(IQueryable<Promotion> query, string? funding, string? scope)
    {
        Validate(funding, "System", "Owner", "Shared");
        Validate(scope, "System", "OwnerSpecific", "GlobalOwnerCampaign", "GlobalSharedCampaign", "Global");
        if (!string.IsNullOrEmpty(funding)) query = query.Where(p => p.WhoBears == funding);
        return scope switch
        {
            "System" => query.Where(p => p.OwnerId == null && p.WhoBears == "System"),
            "OwnerSpecific" => query.Where(p => p.OwnerId != null),
            "GlobalOwnerCampaign" => query.Where(p => p.OwnerId == null && p.WhoBears == "Owner"),
            "GlobalSharedCampaign" => query.Where(p => p.OwnerId == null && p.WhoBears == "Shared"),
            "Global" => query.Where(p => p.OwnerId == null && p.WhoBears != "System"),
            _ => query,
        };
    }

    private static IQueryable<Promotion> WithStatus(IQueryable<Promotion> query, string? status, DateTime now)
    {
        Validate(status, "active", "upcoming", "pending", "paused", "ended", "full", "rejected");
        return status switch
        {
            "pending" => query.Where(p => p.ApprovalStatus == "Pending" || p.ApprovalStatus == "PendingAdmin"),
            "rejected" => query.Where(p => p.ApprovalStatus == "Rejected"),
            "ended" => query.Where(p => p.ApprovalStatus == "Approved" && p.EndAt != null && p.EndAt < now),
            "paused" => query.Where(p => p.ApprovalStatus == "Approved" && !p.IsActive && (p.EndAt == null || p.EndAt >= now)),
            "full" => query.Where(p => p.ApprovalStatus == "Approved" && p.IsActive && (p.EndAt == null || p.EndAt >= now) && p.UsageCount >= p.MaxUsageCount),
            "upcoming" => query.Where(p => p.ApprovalStatus == "Approved" && p.IsActive && (p.EndAt == null || p.EndAt >= now) && p.UsageCount < p.MaxUsageCount && p.StartAt > now),
            "active" => query.Where(p => p.ApprovalStatus == "Approved" && p.IsActive && (p.EndAt == null || p.EndAt >= now) && p.UsageCount < p.MaxUsageCount && p.StartAt <= now),
            _ => query,
        };
    }

    public async Task<PromotionManagementResponse> GetManagementAsync(PromotionManagementFilter filter, CancellationToken ct)
    {
        var all = db.Promotions.AsNoTracking();
        var now = _clock.GetUtcNow().UtcDateTime;
        var summary = new PromotionManagementSummary(
            await all.CountAsync(ct),
            await WithStatus(all, "active", now).CountAsync(ct),
            await WithStatus(all, "upcoming", now).CountAsync(ct),
            await WithStatus(all, "pending", now).CountAsync(ct),
            await WithStatus(all, "active", now).CountAsync(p => p.MaxUsageCount > 0 && (double)p.UsageCount / p.MaxUsageCount >= .8, ct));
        var query = FilterPrograms(all, filter.Funding, filter.Scope);
        if (!string.IsNullOrWhiteSpace(filter.Keyword))
        {
            var keyword = filter.Keyword.Trim().ToLowerInvariant();
            query = query.Where(p => p.Code.ToLower().Contains(keyword) || p.Name.ToLower().Contains(keyword));
        }
        query = WithStatus(query, filter.Status, now);
        var total = await query.CountAsync(ct);
        var size = Math.Clamp(filter.PageSize, 1, 100);
        var page = Math.Clamp(filter.Page, 1, Math.Max(1, (int)Math.Ceiling((double)total / size)));
        var items = await query.OrderByDescending(p => p.CreatedAt).ThenByDescending(p => p.Id)
            .Skip((page - 1) * size).Take(size)
            .Select(p => new PromotionResponse
            {
                Id = p.Id, Code = p.Code, Name = p.Name, Description = p.Description,
                DiscountType = p.DiscountType, DiscountValue = p.DiscountValue,
                MaxDiscountAmount = p.MaxDiscountAmount, MinOrderAmount = p.MinOrderAmount,
                VehicleType = p.VehicleType, WhoBears = p.WhoBears, OwnerBearsPercent = p.OwnerBearsPercent,
                OwnerId = p.OwnerId, OwnerName = db.Users.Where(u => u.Id == p.OwnerId).Select(u => u.FullName).FirstOrDefault(),
                StartAt = p.StartAt, EndAt = p.EndAt, MaxUsageCount = p.MaxUsageCount, UsageCount = p.UsageCount,
                IsActive = p.IsActive, ApprovalStatus = p.ApprovalStatus,
                CreatedByRole = p.CreatedByRole, CreatedByUserId = p.CreatedByUserId, CreatedAt = p.CreatedAt,
                Scope = p.OwnerId != null ? "OwnerSpecific" : p.WhoBears == "Owner" ? "GlobalOwnerCampaign" : p.WhoBears == "Shared" ? "GlobalSharedCampaign" : "System",
                AcceptedOwnerCount = db.OwnerPromotionParticipations.Count(x => x.PromotionId == p.Id && x.Status == "Accepted"),
                RejectedOwnerCount = db.OwnerPromotionParticipations.Count(x => x.PromotionId == p.Id && x.Status == "Rejected"),
                WithdrawnOwnerCount = db.OwnerPromotionParticipations.Count(x => x.PromotionId == p.Id && x.Status == "Withdrawn"),
            }).ToListAsync(ct);
        return new(new(items, total, page, size), summary);
    }

    internal sealed class UsageRow
    {
        public long PromotionId { get; set; }
        public string Code { get; set; } = "";
        public string Name { get; set; } = "";
        public string Funding { get; set; } = "";
        public string Scope { get; set; } = "";
        public string DiscountType { get; set; } = "";
        public string VehicleType { get; set; } = "";
        public DateTime CreatedAt { get; set; }
        public string Status { get; set; } = "";
        public string Category { get; set; } = "";
        public long? OwnerId { get; set; }
        public decimal Discount { get; set; }
        public decimal SystemShare { get; set; }
        public decimal OwnerShare { get; set; }
    }

    internal IQueryable<UsageRow> UsageRows(long? promotionId = null)
        => from u in db.PromotionUsages.AsNoTracking()
           join p in db.Promotions.AsNoTracking() on u.PromotionId equals p.Id
           join b in db.Bookings.AsNoTracking() on u.BookingId equals b.Id into bookings
           from b in bookings.DefaultIfEmpty()
           join v in db.Vehicles.AsNoTracking() on b.VehicleId equals v.Id into vehicles
           from v in vehicles.DefaultIfEmpty()
           where promotionId == null || p.Id == promotionId
           select new UsageRow
           {
               PromotionId = p.Id, Code = p.Code, Name = p.Name,
               Funding = u.WhoBears ?? p.WhoBears,
               Scope = p.OwnerId != null ? "OwnerSpecific" : p.WhoBears == "Owner" ? "GlobalOwnerCampaign" : p.WhoBears == "Shared" ? "GlobalSharedCampaign" : "System",
               DiscountType = p.DiscountType, VehicleType = v == null ? "Unknown" : v.VehicleType,
               CreatedAt = u.CreatedAt, Status = b == null ? "Unknown" : b.Status,
               Category = u.IsReleased ? "Released" : b == null ? "Other" : b.Status == "Completed" ? "Completed" : b.Status == "Cancelled" || b.Status == "Rejected" ? "Other" : "Held",
               OwnerId = u.PromotionOwnerId ?? (b == null ? (long?)null : b.OwnerId),
               Discount = u.DiscountAmount, SystemShare = u.SystemPaidAmount, OwnerShare = u.OwnerPaidAmount,
           };

    internal sealed record Aggregate(long Id, string Code, string Name, string Funding, string Scope,
        string DiscountType, DateTime Day, string Status, string Category,
        int Count, decimal Discount, decimal SystemShare, decimal OwnerShare);

    private static PromotionReportMetrics Metrics(IEnumerable<Aggregate> source)
    {
        var rows = source.ToList();
        var completed = rows.Where(x => x.Category == "Completed").ToList();
        return new()
        {
            Total = rows.Sum(x => x.Count), Completed = completed.Sum(x => x.Count),
            Held = rows.Where(x => x.Category == "Held").Sum(x => x.Count),
            Released = rows.Where(x => x.Category == "Released").Sum(x => x.Count),
            Other = rows.Where(x => x.Category == "Other").Sum(x => x.Count),
            Discount = completed.Sum(x => x.Discount), SystemShare = completed.Sum(x => x.SystemShare),
            OwnerShare = completed.Sum(x => x.OwnerShare),
        };
    }

    public async Task<PromotionReportResponse> GetReportAsync(long? promotionId, PromotionReportFilter filter, CancellationToken ct)
    {
        if (promotionId.HasValue) await RequirePromotion(promotionId.Value, ct);
        Validate(filter.Funding, "System", "Owner", "Shared");
        Validate(filter.Scope, "System", "OwnerSpecific", "GlobalOwnerCampaign", "GlobalSharedCampaign", "Global");
        Validate(filter.VehicleType, "Car", "Motorbike");
        var today = DateOnly.FromDateTime(_clock.GetUtcNow().UtcDateTime.AddHours(7));
        var to = filter.To ?? today;
        var from = filter.From ?? to.AddDays(-29);
        if (promotionId.HasValue && !filter.From.HasValue)
        {
            var first = await db.PromotionUsages.Where(u => u.PromotionId == promotionId).MinAsync(u => (DateTime?)u.CreatedAt, ct);
            from = first.HasValue ? DateOnly.FromDateTime(first.Value.AddHours(7)) : to;
        }
        if (to < from || to > today || from.Year < 2000 || to == DateOnly.MaxValue)
            throw new ValidationException(["Khoảng ngày báo cáo không hợp lệ."]);
        if (!promotionId.HasValue && to.DayNumber - from.DayNumber > 365)
            throw new ValidationException(["Báo cáo tổng hợp hỗ trợ tối đa 366 ngày mỗi lần."]);
        var start = VietnamTime.StartOfDayUtc(from);
        var end = VietnamTime.StartOfDayUtc(to.AddDays(1));
        var query = UsageRows(promotionId).Where(x => x.CreatedAt >= start && x.CreatedAt < end);
        if (!string.IsNullOrEmpty(filter.Funding)) query = query.Where(x => x.Funding == filter.Funding);
        if (!string.IsNullOrEmpty(filter.Scope)) query = filter.Scope == "Global"
            ? query.Where(x => x.Scope == "GlobalOwnerCampaign" || x.Scope == "GlobalSharedCampaign")
            : query.Where(x => x.Scope == filter.Scope);
        if (!string.IsNullOrEmpty(filter.VehicleType)) query = query.Where(x => x.VehicleType == filter.VehicleType);

        // Aggregate in SQL, not one request per campaign or a download of all usages.
        var aggregates = await AggregateQuery(query).ToListAsync(ct);
        var monthly = to.DayNumber - from.DayNumber > 92;
        var trend = aggregates.GroupBy(x => monthly ? x.Day.ToString("yyyy-MM") : x.Day.ToString("yyyy-MM-dd"))
            .ToDictionary(g => g.Key, g => Metrics(g));
        var points = new List<PromotionReportPoint>();
        for (var day = monthly ? new DateOnly(from.Year, from.Month, 1) : from; day <= to; day = monthly ? day.AddMonths(1) : day.AddDays(1))
        {
            var key = day.ToString(monthly ? "yyyy-MM" : "yyyy-MM-dd");
            points.Add(new(key, trend.GetValueOrDefault(key) ?? new()));
        }
        return new()
        {
            From = from, To = to, Granularity = monthly ? "Month" : "Day", GeneratedAt = _clock.GetUtcNow().UtcDateTime,
            Summary = Metrics(aggregates), Trend = points,
            Campaigns = aggregates.GroupBy(x => new { x.Id, x.Code, x.Name, x.Funding, x.Scope, x.DiscountType })
                .Select(g => new PromotionReportCampaign(g.Key.Id, g.Key.Code, g.Key.Name, g.Key.Funding,
                    g.Key.Scope, g.Key.DiscountType, filter.VehicleType ?? "All", Metrics(g)))
                .OrderByDescending(x => x.Metrics.Discount).ThenBy(x => x.Id).ToList(),
            BookingStatuses = aggregates.GroupBy(x => x.Status)
                .Select(g => new PromotionReportStatus(g.Key, g.Sum(x => x.Count))).ToList(),
        };
    }

    internal static IQueryable<Aggregate> AggregateQuery(IQueryable<UsageRow> query)
        => query.GroupBy(x => new
        {
            x.PromotionId, x.Code, x.Name, x.Funding, x.Scope, x.DiscountType,
            Day = x.CreatedAt.AddHours(7).Date, x.Status, x.Category,
        }).Select(g => new Aggregate(g.Key.PromotionId, g.Key.Code, g.Key.Name, g.Key.Funding,
            g.Key.Scope, g.Key.DiscountType, g.Key.Day, g.Key.Status, g.Key.Category,
            g.Count(), g.Sum(x => x.Discount), g.Sum(x => x.SystemShare), g.Sum(x => x.OwnerShare)));

    public async Task<PromotionPage<PromotionReportUsage>> GetUsagesAsync(long promotionId, int page, int pageSize, string? category, CancellationToken ct)
    {
        await RequirePromotion(promotionId, ct);
        Validate(category, "Completed", "Held", "Released", "Other");
        // Idempotent reads retain released rows and immutable allocation fields.
        var query = from u in db.PromotionUsages.AsNoTracking()
                    join b in db.Bookings.AsNoTracking() on u.BookingId equals b.Id into bookings
                    from b in bookings.DefaultIfEmpty()
                    join customer in db.Users.AsNoTracking() on u.UserId equals customer.Id into customers
                    from customer in customers.DefaultIfEmpty()
                    where u.PromotionId == promotionId
                    select new PromotionReportUsage
                    {
                        Id = u.Id, PromotionId = u.PromotionId, BookingId = u.BookingId,
                        BookingCode = b == null ? "" : b.BookingCode,
                        BookingStatus = b == null ? "Unknown" : b.Status,
                        Category = u.IsReleased ? "Released" : b == null ? "Other" : b.Status == "Completed" ? "Completed" : b.Status == "Cancelled" || b.Status == "Rejected" ? "Other" : "Held",
                        UserId = u.UserId, UserName = customer == null ? null : customer.FullName,
                        OwnerId = u.PromotionOwnerId ?? (b == null ? (long?)null : b.OwnerId),
                        OwnerName = db.Users.Where(o => o.Id == (u.PromotionOwnerId ?? (b == null ? (long?)null : b.OwnerId))).Select(o => o.FullName).FirstOrDefault(),
                        DiscountAmount = u.DiscountAmount, SystemPaidAmount = u.SystemPaidAmount, OwnerPaidAmount = u.OwnerPaidAmount,
                        WhoBears = u.WhoBears, PromotionOwnerId = u.PromotionOwnerId,
                        CreatedAt = u.CreatedAt, IsReleased = u.IsReleased, ReleasedAt = u.ReleasedAt, ReleaseReason = u.ReleaseReason,
                    };
        if (!string.IsNullOrEmpty(category)) query = query.Where(x => x.Category == category);
        var total = await query.CountAsync(ct);
        var size = Math.Clamp(pageSize, 1, 100);
        page = Math.Clamp(page, 1, Math.Max(1, (int)Math.Ceiling((double)total / size)));
        var items = await query.OrderByDescending(x => x.CreatedAt).ThenByDescending(x => x.Id)
            .Skip((page - 1) * size).Take(size).ToListAsync(ct);
        return new(items, total, page, size);
    }

    public async Task<PromotionPage<PromotionReportOwner>> GetOwnersAsync(long promotionId, int page, int pageSize, CancellationToken ct)
    {
        var promotion = await RequirePromotion(promotionId, ct);
        if (promotion.OwnerId != null || promotion.WhoBears == "System")
            throw new ValidationException(["Chương trình này không có danh sách chủ xe tham gia."]);
        var activeOwnerIds = from ur in db.UserRoles join r in db.Roles on ur.RoleId equals r.Id
                             where r.Name == "Owner" select ur.UserId;
        var query = db.Users.AsNoTracking().Where(u =>
            (u.Status == "Active" && activeOwnerIds.Contains(u.Id)) ||
            db.OwnerPromotionParticipations.Any(p => p.PromotionId == promotionId && p.OwnerId == u.Id));
        var total = await query.CountAsync(ct);
        var size = Math.Clamp(pageSize, 1, 100);
        page = Math.Clamp(page, 1, Math.Max(1, (int)Math.Ceiling((double)total / size)));
        var owners = await query.OrderBy(u => u.FullName).ThenBy(u => u.Id).Skip((page - 1) * size).Take(size)
            .Select(u => new { u.Id, u.FullName }).ToListAsync(ct);
        var ids = owners.Select(x => x.Id).ToArray();
        var participations = await db.OwnerPromotionParticipations.AsNoTracking()
            .Where(x => x.PromotionId == promotionId && ids.Contains(x.OwnerId)).ToDictionaryAsync(x => x.OwnerId, ct);
        var rows = await UsageRows(promotionId).Where(x => x.OwnerId != null && ids.Contains(x.OwnerId.Value))
            .GroupBy(x => new { x.OwnerId, x.Category })
            .Select(g => new { g.Key.OwnerId, g.Key.Category, Count = g.Count(), Discount = g.Sum(x => x.Discount), System = g.Sum(x => x.SystemShare), Owner = g.Sum(x => x.OwnerShare) })
            .ToListAsync(ct);
        return new(owners.Select(owner =>
        {
            participations.TryGetValue(owner.Id, out var participation);
            var metrics = Metrics(rows.Where(x => x.OwnerId == owner.Id).Select(x =>
                new Aggregate(0, "", "", "", "", "", default, "", x.Category, x.Count, x.Discount, x.System, x.Owner)));
            // A withdrawn/rejected owner can still have valid historical usage.
            return new PromotionReportOwner(owner.Id, owner.FullName, participation?.Status ?? "Pending",
                participation?.AcceptedAt, participation?.UpdatedAt, metrics);
        }).ToList(), total, page, size);
    }

    private async Task<Promotion> RequirePromotion(long id, CancellationToken ct)
        => await db.Promotions.AsNoTracking().FirstOrDefaultAsync(p => p.Id == id, ct)
            ?? throw new NotFoundException("Không tìm thấy chương trình khuyến mãi.");
}
