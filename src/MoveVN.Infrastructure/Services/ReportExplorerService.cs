using System.Data;
using Microsoft.EntityFrameworkCore;
using MoveVN.Application.Modules.Reporting.DTOs;
using MoveVN.Application.Modules.Reporting.Interfaces;
using MoveVN.Infrastructure.Persistence;

namespace MoveVN.Infrastructure.Services;

/// <summary>Report queries only; operational booking/contract/inspection services are unchanged.</summary>
public sealed class ReportExplorerService(AppDbContext db, IReportActivityReader activity) : IReportExplorerService
{
    public async Task<BookingExplorerReport> BookingsAsync(ReportPeriod p, ReportExplorerRequest request, CancellationToken ct = default)
    {
        await using var tx = db.Database.IsRelational() ? await db.Database.BeginTransactionAsync(IsolationLevel.RepeatableRead, ct) : null;
        var cohort = db.Bookings.AsNoTracking().Where(b => b.CreatedAt >= p.StartUtc && b.CreatedAt < p.EndUtc);
        var counts = await cohort.GroupBy(b => b.Status).Select(g => new { Status = g.Key, Count = g.Count() }).ToListAsync(ct);
        var total = counts.Sum(x => x.Count);
        var statuses = BookingReportSummary.Statuses.Concat(counts.Select(x => x.Status)).Distinct()
            .Select(status => { var count = counts.FirstOrDefault(x => x.Status == status)?.Count ?? 0;
                return new BookingStatusMetric(status, count, total == 0 ? 0 : Math.Round(100m * count / total, 2)); }).ToList();
        var query = from b in cohort
                    join v in db.Vehicles.AsNoTracking() on b.VehicleId equals v.Id
                    join c in db.Users.AsNoTracking() on b.CustomerId equals c.Id
                    join o in db.Users.AsNoTracking() on b.OwnerId equals o.Id
                    select new { b, VehicleName = v.Brand.Name + " " + v.Model.Name, CustomerName = c.FullName, OwnerName = o.FullName };
        if (!string.IsNullOrEmpty(request.Status)) query = query.Where(x => x.b.Status == request.Status);
        var keyword = request.Keyword?.Trim().ToLowerInvariant();
        if (!string.IsNullOrEmpty(keyword)) query = query.Where(x => x.b.BookingCode.ToLower().Contains(keyword)
            || x.VehicleName.ToLower().Contains(keyword) || x.CustomerName.ToLower().Contains(keyword) || x.OwnerName.ToLower().Contains(keyword));
        var filtered = await query.CountAsync(ct);
        var financialReader = new BookingFinancialReportReader(db);
        var financials = await financialReader.TotalsAsync(query.Select(x => x.b), ct);
        var items = await query.OrderByDescending(x => x.b.CreatedAt).ThenByDescending(x => x.b.Id)
            .Skip((request.Page - 1) * request.PageSize).Take(request.PageSize)
            .Select(x => new BookingReportRow(x.b.Id, x.b.BookingCode, x.b.VehicleId, x.VehicleName, x.CustomerName, x.OwnerName,
                x.b.Status, x.b.CreatedAt, x.b.StartDate, x.b.EndDate, x.b.TotalAmount)).ToListAsync(ct);
        var ids = items.Select(x => x.Id).ToArray();
        var rowFinancials = await financialReader.RowsAsync(cohort.Where(b => ids.Contains(b.Id)), ct);
        items = items.Select(x => x with { Financials = rowFinancials[x.Id] }).ToList();
        if (tx is not null) await tx.CommitAsync(ct);
        return new(new(total, statuses), new(items, filtered, request.Page, request.PageSize)) { Financials = financials };
    }

    public async Task<VehicleExplorerReport> VehiclesAsync(ReportPeriod p, ReportExplorerRequest request, CancellationToken ct = default)
    {
        await using var tx = db.Database.IsRelational() ? await db.Database.BeginTransactionAsync(IsolationLevel.RepeatableRead, ct) : null;
        // Fleet existing by the end of the selected period, including pending/hidden vehicles.
        var fleetInPeriod = db.Vehicles.AsNoTracking().Where(v => v.CreatedAt < p.EndUtc);
        // Keep choices available when filters produce no results, so users can change or clear them.
        var catalog = await fleetInPeriod.Select(v => new { v.BrandId, BrandName = v.Brand.Name,
            BrandType = v.Brand.VehicleType, v.ModelId, ModelName = v.Model.Name, v.VehicleType,
            City = v.Area != null ? v.Area.Province : null }).Distinct().ToListAsync(ct);
        var options = new VehicleReportFilterOptions(
            catalog.Select(v => v.VehicleType).Distinct().Order().ToList(),
            catalog.Select(v => new VehicleReportBrand(v.BrandId, v.BrandName, v.BrandType)).Distinct().OrderBy(v => v.Name).ThenBy(v => v.Id).ToList(),
            catalog.Select(v => new VehicleReportModel(v.ModelId, v.BrandId, v.ModelName)).Distinct().OrderBy(v => v.Name).ThenBy(v => v.Id).ToList(),
            catalog.Where(v => !string.IsNullOrWhiteSpace(v.City)).Select(v => v.City!).Distinct().Order().ToList());
        var fleet = fleetInPeriod;
        if (!string.IsNullOrEmpty(request.VehicleType)) fleet = fleet.Where(v => v.VehicleType == request.VehicleType);
        if (request.BrandId.HasValue) fleet = fleet.Where(v => v.BrandId == request.BrandId.Value);
        if (request.ModelId.HasValue) fleet = fleet.Where(v => v.ModelId == request.ModelId.Value);
        var city = request.City?.Trim();
        if (!string.IsNullOrEmpty(city)) fleet = fleet.Where(v => v.Area != null && v.Area.Province == city);
        var eligible = db.Bookings.AsNoTracking().Where(b => (b.Status == "Approved" || b.Status == "DepositPaid"
            || b.Status == "Confirmed" || b.Status == "InProgress" || b.Status == "Completed")
            && b.StartDate < p.EndUtc && b.EndDate > p.StartUtc && b.EndDate > b.StartDate && b.CreatedAt < p.EndUtc
            && fleet.Any(v => v.Id == b.VehicleId));
        var total = await fleet.CountAsync(ct);
        var withBookings = await eligible.Select(b => b.VehicleId).Distinct().CountAsync(ct);
        // Compact rental intervals only, no booking/customer payload. Daily sets deduplicate overlapping rentals per vehicle.
        var intervals = await eligible.Select(b => new { b.VehicleId, b.StartDate, b.EndDate, b.TotalAmount }).ToListAsync(ct);
        var dailySets = Enumerable.Range(0, p.Days).Select(_ => new HashSet<long>()).ToArray();
        var dailyCounts = new int[p.Days];
        var vehicleDays = new Dictionary<long, HashSet<int>>();
        foreach (var interval in intervals)
        {
            var from = Math.Max(0, DateOnly.FromDateTime(interval.StartDate.AddHours(7)).DayNumber - p.FromDate.DayNumber);
            // End is exclusive, including rentals ending exactly at Vietnamese midnight.
            var until = Math.Min(p.Days - 1, DateOnly.FromDateTime(interval.EndDate.AddTicks(-1).AddHours(7)).DayNumber - p.FromDate.DayNumber);
            if (!vehicleDays.TryGetValue(interval.VehicleId, out var days)) vehicleDays[interval.VehicleId] = days = [];
            for (var i = from; i <= until; i++) { dailySets[i].Add(interval.VehicleId); dailyCounts[i]++; days.Add(i); }
        }
        var query = fleet.Select(v => new { v.Id, Name = v.Brand.Name + " " + v.Model.Name, v.LicensePlate, v.VehicleType, v.Status,
            Count = eligible.Count(b => b.VehicleId == v.Id) });
        if (request.OnlyWithoutBookings) query = query.Where(v => v.Count == 0);
        var keyword = request.Keyword?.Trim().ToLowerInvariant();
        if (!string.IsNullOrEmpty(keyword)) query = query.Where(v => v.Name.ToLower().Contains(keyword) || v.LicensePlate.ToLower().Contains(keyword));
        var filtered = await query.CountAsync(ct);
        var page = await query.OrderByDescending(v => v.Count).ThenBy(v => v.Id).Skip((request.Page - 1) * request.PageSize).Take(request.PageSize).ToListAsync(ct);
        var items = page.Select(v => new VehicleUsageRow(v.Id, v.Name, v.LicensePlate, v.VehicleType, v.Status, v.Count,
            vehicleDays.TryGetValue(v.Id, out var days) ? days.Count : 0)).ToList();
        // Group the complete period, independent of the individual-vehicle table's search and pagination.
        // Only compact fleet/booking projections are read; no booking or payment workflows are invoked.
        var fleetGroups = await fleet.Select(v => new { v.Id, v.BrandId, BrandName = v.Brand.Name, v.VehicleType,
            v.ModelId, ModelName = v.Model.Name, v.VariantId, VariantName = v.Variant != null ? v.Variant.Name : null }).ToListAsync(ct);
        var bookingsByVehicle = intervals.GroupBy(b => b.VehicleId)
            .ToDictionary(g => g.Key, g => new { Count = g.Count(), Value = g.Sum(b => b.TotalAmount) });
        var summaryRows = fleetGroups.Select(v => new { v.Id, v.BrandId, v.BrandName, v.VehicleType,
            v.ModelId, v.ModelName, v.VariantId, v.VariantName,
            Bookings = bookingsByVehicle.GetValueOrDefault(v.Id)?.Count ?? 0,
            BookingValue = bookingsByVehicle.GetValueOrDefault(v.Id)?.Value ?? 0m,
            BookedDays = vehicleDays.TryGetValue(v.Id, out var days) ? days.Count : 0 }).ToList();
        var brands = summaryRows.GroupBy(v => new { v.BrandId, v.BrandName })
            .Select(g => new VehicleUsageSummary(g.Key.BrandId.ToString(), g.Key.BrandName, g.Count(), g.Count(v => v.Bookings > 0),
                g.Sum(v => v.Bookings), g.Sum(v => v.BookedDays), g.Sum(v => v.BookingValue)))
            .OrderByDescending(g => g.Bookings).ThenBy(g => g.Key).ToList();
        var models = summaryRows.GroupBy(v => new { v.BrandId, v.BrandName, v.ModelId, v.ModelName })
            .Select(g => new VehicleUsageSummary(g.Key.ModelId.ToString(), g.Key.ModelName, g.Count(), g.Count(v => v.Bookings > 0),
                g.Sum(v => v.Bookings), g.Sum(v => v.BookedDays), g.Sum(v => v.BookingValue)) { BrandName = g.Key.BrandName })
            .OrderByDescending(g => g.Bookings).ThenBy(g => g.Key).ToList();
        // Vehicles without a variant remain visible in a separate bucket for each model.
        var variants = summaryRows.GroupBy(v => new { v.BrandId, v.BrandName, v.ModelId, v.ModelName, v.VariantId, v.VariantName })
            .Select(g => new VehicleUsageSummary(g.Key.VariantId.HasValue ? $"variant-{g.Key.VariantId}" : $"model-{g.Key.ModelId}-unspecified",
                g.Key.VariantName ?? "", g.Count(), g.Count(v => v.Bookings > 0), g.Sum(v => v.Bookings),
                g.Sum(v => v.BookedDays), g.Sum(v => v.BookingValue)) { BrandName = g.Key.BrandName, ModelName = g.Key.ModelName })
            .OrderByDescending(g => g.Bookings).ThenBy(g => g.Key).ToList();
        var types = summaryRows.GroupBy(v => v.VehicleType)
            .Select(g => new VehicleUsageSummary(g.Key, g.Key, g.Count(), g.Count(v => v.Bookings > 0),
                g.Sum(v => v.Bookings), g.Sum(v => v.BookedDays), g.Sum(v => v.BookingValue)))
            .OrderByDescending(g => g.Bookings).ThenBy(g => g.Key).ToList();
        var daily = Enumerable.Range(0, p.Days).Select(i => new VehicleUsageDay(p.FromDate.AddDays(i).ToString("yyyy-MM-dd"), dailySets[i].Count, dailyCounts[i])).ToList();
        if (tx is not null) await tx.CommitAsync(ct);
        return new(total, withBookings, total - withBookings, daily, new(items, filtered, request.Page, request.PageSize)) {
            Brands = brands, Models = models, Variants = variants, Types = types, FilterOptions = options,
        };
    }

    public async Task<UserExplorerReport> UsersAsync(ReportPeriod p, ReportExplorerRequest request, CancellationToken ct = default)
    {
        await using var tx = db.Database.IsRelational() ? await db.Database.BeginTransactionAsync(IsolationLevel.RepeatableRead, ct) : null;
        var cohort = db.Users.AsNoTracking().Where(u => u.CreatedAt >= p.StartUtc && u.CreatedAt < p.EndUtc);
        var total = await cohort.CountAsync(ct);
        var daily = await cohort.GroupBy(u => u.CreatedAt.AddHours(7).Date).Select(g => new { Day = g.Key, Count = g.Count() }).ToListAsync(ct);
        var grouped = daily.GroupBy(x => p.Bucket(DateOnly.FromDateTime(x.Day))).ToDictionary(g => g.Key, g => g.Sum(x => x.Count));
        var trend = Enumerable.Range(0, p.Days).Select(i => p.Bucket(p.FromDate.AddDays(i))).Distinct()
            .Select(date => new AccountCreationPoint(date.ToString("yyyy-MM-dd"), grouped.GetValueOrDefault(date))).ToList();
        var keyword = request.Keyword?.Trim().ToLowerInvariant();
        var filteredQuery = string.IsNullOrEmpty(keyword) ? cohort : cohort.Where(u => u.FullName.ToLower().Contains(keyword));
        var filtered = await filteredQuery.CountAsync(ct);
        var users = await filteredQuery.OrderByDescending(u => u.CreatedAt).ThenByDescending(u => u.Id)
            .Skip((request.Page - 1) * request.PageSize).Take(request.PageSize).Select(u => new { u.Id, u.FullName, u.Status, u.CreatedAt }).ToListAsync(ct);
        var ids = users.Select(u => u.Id).ToArray();
        var roles = await (from ur in db.UserRoles.AsNoTracking() join r in db.Roles.AsNoTracking() on ur.RoleId equals r.Id
                           where ids.Contains(ur.UserId) select new { ur.UserId, r.Name }).ToListAsync(ct);
        var items = users.Select(u => new NewUserReportRow(u.Id, u.FullName, u.Status, u.CreatedAt,
            roles.Where(r => r.UserId == u.Id).Select(r => r.Name ?? "Unknown").Order().ToList())).ToList();
        if (tx is not null) await tx.CommitAsync(ct);
        // MongoDB is a separate source and cannot share the PostgreSQL snapshot.
        return new(total, trend, new(items, filtered, request.Page, request.PageSize), await activity.ReadAsync(p, ct));
    }
}
