using System.Data;
using Microsoft.EntityFrameworkCore;
using MoveVN.Application.Modules.Reporting.DTOs;
using MoveVN.Application.Modules.Reporting.Interfaces;
using MoveVN.Domain.Entities;
using MoveVN.Domain.Enums;
using MoveVN.Infrastructure.Persistence;

namespace MoveVN.Infrastructure.Services;

/// <summary>Read-only reports. No booking, payment or support workflow is invoked or changed.</summary>
public sealed class StatisticalReportService(AppDbContext db) : IStatisticalReportService
{
    public async Task<StatisticalReportResponse> GetAsync(ReportPeriod period, CancellationToken ct = default)
    {
        // All sections observe the same database snapshot even while operational data changes.
        await using var transaction = db.Database.IsRelational()
            ? await db.Database.BeginTransactionAsync(IsolationLevel.RepeatableRead, ct) : null;
        var generatedAt = DateTime.UtcNow;
        var summary = await MetricsAsync(period, ct);
        var previous = await MetricsAsync(period.Previous, ct);
        var snapshot = await SnapshotAsync(ct);
        var trend = await TrendAsync(period, ct);
        var bookings = Bookings(period);
        var financials = await new BookingFinancialReportReader(db).TotalsAsync(bookings, ct);
        var tickets = Tickets(period);
        var bookingStatuses = await bookings.GroupBy(x => x.Status)
            .OrderByDescending(g => g.Count()).ThenBy(g => g.Key).Select(g => new ReportBreakdown(g.Key, g.Count())).ToListAsync(ct);
        var vehicleTypes = await (from b in bookings
                                  join v in db.Vehicles.AsNoTracking() on b.VehicleId equals v.Id into vehicles
                                  from v in vehicles.DefaultIfEmpty()
                                  group b by v == null ? "Unknown" : v.VehicleType into g
                                  select new { Key = g.Key, Count = g.Count() })
            .OrderByDescending(x => x.Count).ThenBy(x => x.Key).Select(x => new ReportBreakdown(x.Key, x.Count)).ToListAsync(ct);
        var ticketStatuses = await tickets.GroupBy(x => x.Status)
            .OrderByDescending(g => g.Count()).ThenBy(g => g.Key).Select(g => new ReportBreakdown(g.Key, g.Count())).ToListAsync(ct);
        var ticketCategories = await tickets.GroupBy(x => x.Category)
            .OrderByDescending(g => g.Count()).ThenBy(g => g.Key).Select(g => new ReportBreakdown(g.Key, g.Count())).ToListAsync(ct);
        var ticketPriorities = await tickets.GroupBy(x => x.Priority)
            .OrderByDescending(g => g.Count()).ThenBy(g => g.Key).Select(g => new ReportBreakdown(g.Key, g.Count())).ToListAsync(ct);
        var disputeStatuses = await db.Disputes.AsNoTracking().Where(x => x.CreatedAt >= period.StartUtc && x.CreatedAt < period.EndUtc)
            .GroupBy(x => x.Status).OrderByDescending(g => g.Count()).ThenBy(g => g.Key)
            .Select(g => new ReportBreakdown(g.Key, g.Count())).ToListAsync(ct);
        var topVehicles = await (from b in bookings
                                  group b by b.VehicleId into g
                                  select new
                                  {
                                      VehicleId = g.Key, Total = g.Count(),
                                      Completed = g.Count(b => b.Status == "Completed"),
                                      Value = g.Sum(b => b.Status == "Completed" ? b.TotalAmount : 0m)
                                  }).OrderByDescending(x => x.Completed).ThenByDescending(x => x.Value)
            .ThenByDescending(x => x.Total).ThenBy(x => x.VehicleId).Take(10).ToListAsync(ct);
        var ids = topVehicles.Select(x => x.VehicleId).ToArray();
        var vehicleNames = await db.Vehicles.AsNoTracking().Where(v => ids.Contains(v.Id))
            .Select(v => new { v.Id, Name = v.Brand.Name + " " + v.Model.Name, v.VehicleType }).ToDictionaryAsync(v => v.Id, ct);
        var staff = await StaffAsync(period, ct);
        var result = new StatisticalReportResponse
        {
            Period = period, ComparisonPeriod = period.Previous, GeneratedAt = generatedAt,
            Summary = summary, PreviousSummary = previous, Snapshot = snapshot, Trend = trend,
            BookingFinancials = financials,
            BookingStatuses = bookingStatuses, VehicleTypes = vehicleTypes,
            TicketStatuses = ticketStatuses, TicketCategories = ticketCategories, TicketPriorities = ticketPriorities,
            DisputeStatuses = disputeStatuses, StaffPerformance = staff,
            TopVehicles = topVehicles.Select(v => new TopVehicleReport(v.VehicleId,
                vehicleNames.TryGetValue(v.VehicleId, out var vehicle) ? vehicle.Name : $"Xe #{v.VehicleId}",
                vehicleNames.TryGetValue(v.VehicleId, out var type) ? type.VehicleType : "Unknown",
                v.Total, v.Completed, v.Value)).ToList()
        };
        if (transaction is not null) await transaction.CommitAsync(ct);
        return result;
    }

    private IQueryable<Booking> Bookings(ReportPeriod p) => db.Bookings.AsNoTracking()
        .Where(x => x.CreatedAt >= p.StartUtc && x.CreatedAt < p.EndUtc);
    private IQueryable<SupportTicket> Tickets(ReportPeriod p) => db.SupportTickets.AsNoTracking()
        .Where(x => x.CreatedAt >= p.StartUtc && x.CreatedAt < p.EndUtc);
    private IQueryable<WalletTransaction> Revenue(ReportPeriod p) => db.WalletTransactions.AsNoTracking()
        .Where(x => x.Type == WalletTransactionType.PlatformFeeRevenue && x.Status == "Completed"
            && x.CreatedAt >= p.StartUtc && x.CreatedAt < p.EndUtc);

    // First completion per booking, independent of later edits to Booking.UpdatedAt.
    private IQueryable<DateTime> Completions(ReportPeriod p) => db.BookingStatusHistory.AsNoTracking()
        .Where(h => h.ToStatus == "Completed").GroupBy(h => h.BookingId)
        .Select(g => g.Min(h => h.CreatedAt)).Where(date => date >= p.StartUtc && date < p.EndUtc);

    private async Task<ReportMetrics> MetricsAsync(ReportPeriod p, CancellationToken ct)
    {
        var booking = await Bookings(p).GroupBy(_ => 1).Select(g => new
        {
            Total = g.Count(), Completed = g.Count(x => x.Status == "Completed"),
            Cancelled = g.Count(x => x.Status == "Cancelled"), Rejected = g.Count(x => x.Status == "Rejected"),
            Value = g.Sum(x => x.TotalAmount)
        }).SingleOrDefaultAsync(ct);
        var revenue = await Revenue(p).GroupBy(_ => 1)
            .Select(g => new { Amount = g.Sum(x => x.Amount), Count = g.Count() }).SingleOrDefaultAsync(ct);
        var resolved = db.SupportTickets.AsNoTracking().Where(x => (x.Status == "Resolved" || x.Status == "Closed")
            && x.ResolvedAt >= p.StartUtc && x.ResolvedAt < p.EndUtc);
        var resolvedCount = await resolved.CountAsync(ct);
        var average = await resolved.Where(x => x.ResolvedAt >= x.CreatedAt)
            .Select(x => (double?)(x.ResolvedAt!.Value - x.CreatedAt).TotalHours).AverageAsync(ct);
        return new ReportMetrics
        {
            BookingsCreated = booking?.Total ?? 0, CompletedBookings = booking?.Completed ?? 0,
            CancelledBookings = booking?.Cancelled ?? 0, RejectedBookings = booking?.Rejected ?? 0,
            BookingValue = booking?.Value ?? 0, RecordedRevenue = revenue?.Amount ?? 0,
            RevenueTransactions = revenue?.Count ?? 0, CompletionEvents = await Completions(p).CountAsync(ct),
            NewUsers = await db.Users.CountAsync(x => x.CreatedAt >= p.StartUtc && x.CreatedAt < p.EndUtc, ct),
            NewVehicles = await db.Vehicles.CountAsync(x => x.CreatedAt >= p.StartUtc && x.CreatedAt < p.EndUtc, ct),
            TicketsCreated = await Tickets(p).CountAsync(ct), TicketsResolved = resolvedCount,
            AverageResolutionHours = average.HasValue ? Math.Round((decimal)average.Value, 2) : null,
            DisputesCreated = await db.Disputes.CountAsync(x => x.CreatedAt >= p.StartUtc && x.CreatedAt < p.EndUtc, ct),
            DisputesResolved = await db.Disputes.CountAsync(x => (x.Status == "Resolved" || x.Status == "Closed")
                && (x.ResolvedAt ?? x.ClosedAt) >= p.StartUtc && (x.ResolvedAt ?? x.ClosedAt) < p.EndUtc, ct)
        };
    }

    private async Task<ReportSnapshot> SnapshotAsync(CancellationToken ct)
    {
        var users = await db.Users.AsNoTracking().GroupBy(_ => 1)
            .Select(g => new { Total = g.Count(), Active = g.Count(x => x.Status == "Active") }).SingleOrDefaultAsync(ct);
        var vehicles = await db.Vehicles.AsNoTracking().GroupBy(_ => 1)
            .Select(g => new { Total = g.Count(), Approved = g.Count(x => x.Status == "Approved"), Pending = g.Count(x => x.Status == "Pending") }).SingleOrDefaultAsync(ct);
        var bookings = await db.Bookings.AsNoTracking().GroupBy(_ => 1)
            .Select(g => new { Pending = g.Count(x => x.Status == "Pending"), Active = g.Count(x => x.Status == "Approved" || x.Status == "DepositPaid" || x.Status == "Confirmed" || x.Status == "InProgress") }).SingleOrDefaultAsync(ct);
        var tickets = await db.SupportTickets.AsNoTracking().Where(x => x.Status == "Open" || x.Status == "InProgress")
            .GroupBy(_ => 1).Select(g => new { Open = g.Count(), Unassigned = g.Count(x => x.AssignedStaffId == null), Urgent = g.Count(x => x.Priority == "Urgent") }).SingleOrDefaultAsync(ct);
        return new ReportSnapshot
        {
            TotalUsers = users?.Total ?? 0, ActiveUsers = users?.Active ?? 0,
            TotalVehicles = vehicles?.Total ?? 0, ApprovedVehicles = vehicles?.Approved ?? 0, PendingVehicles = vehicles?.Pending ?? 0,
            PendingBookings = bookings?.Pending ?? 0, ActiveBookings = bookings?.Active ?? 0,
            OpenTickets = tickets?.Open ?? 0, UnassignedTickets = tickets?.Unassigned ?? 0, UrgentTickets = tickets?.Urgent ?? 0,
            OpenDisputes = await db.Disputes.CountAsync(x => x.Status != "Resolved" && x.Status != "Closed", ct)
        };
    }

    private async Task<List<ReportTrendPoint>> TrendAsync(ReportPeriod p, CancellationToken ct)
    {
        var bookings = await Bookings(p).GroupBy(x => x.CreatedAt.AddHours(7).Date)
            .Select(g => new DailyCount(g.Key, g.Count())).ToListAsync(ct);
        var completedDays = await Completions(p).GroupBy(date => date.AddHours(7).Date)
            .Select(g => new DailyCount(g.Key, g.Count())).ToListAsync(ct);
        var revenue = await Revenue(p).GroupBy(x => x.CreatedAt.AddHours(7).Date)
            .Select(g => new DailyAmount(g.Key, g.Sum(x => x.Amount))).ToListAsync(ct);
        var users = await db.Users.AsNoTracking().Where(x => x.CreatedAt >= p.StartUtc && x.CreatedAt < p.EndUtc)
            .GroupBy(x => x.CreatedAt.AddHours(7).Date).Select(g => new DailyCount(g.Key, g.Count())).ToListAsync(ct);
        var vehicles = await db.Vehicles.AsNoTracking().Where(x => x.CreatedAt >= p.StartUtc && x.CreatedAt < p.EndUtc)
            .GroupBy(x => x.CreatedAt.AddHours(7).Date).Select(g => new DailyCount(g.Key, g.Count())).ToListAsync(ct);
        var tickets = await Tickets(p).GroupBy(x => x.CreatedAt.AddHours(7).Date)
            .Select(g => new DailyCount(g.Key, g.Count())).ToListAsync(ct);
        Dictionary<DateOnly, int> Counts(List<DailyCount> source) => source.GroupBy(x => p.Bucket(DateOnly.FromDateTime(x.Date)))
            .ToDictionary(g => g.Key, g => g.Sum(x => x.Count));
        var bookingCounts = Counts(bookings); var userCounts = Counts(users); var vehicleCounts = Counts(vehicles); var ticketCounts = Counts(tickets);
        var completionCounts = Counts(completedDays);
        var amounts = revenue.GroupBy(x => p.Bucket(DateOnly.FromDateTime(x.Date))).ToDictionary(g => g.Key, g => g.Sum(x => x.Amount));
        // Enumerating days also creates empty buckets and clips partial weeks/months to the selected period.
        return Enumerable.Range(0, p.Days).Select(i => p.Bucket(p.FromDate.AddDays(i))).Distinct().Select(date =>
            new ReportTrendPoint(date.ToString("yyyy-MM-dd"), p.Granularity == "month" ? date.ToString("MM/yyyy") : date.ToString("dd/MM/yyyy"),
                bookingCounts.GetValueOrDefault(date), completionCounts.GetValueOrDefault(date), amounts.GetValueOrDefault(date),
                userCounts.GetValueOrDefault(date), vehicleCounts.GetValueOrDefault(date), ticketCounts.GetValueOrDefault(date))).ToList();
    }

    private async Task<List<StaffTicketReport>> StaffAsync(ReportPeriod p, CancellationToken ct)
    {
        var assigned = await Tickets(p).Where(x => x.AssignedStaffId != null).GroupBy(x => x.AssignedStaffId!.Value)
            .Select(g => new { Id = g.Key, Count = g.Count() }).ToDictionaryAsync(x => x.Id, ct);
        var open = await db.SupportTickets.AsNoTracking().Where(x => x.AssignedStaffId != null && (x.Status == "Open" || x.Status == "InProgress"))
            .GroupBy(x => x.AssignedStaffId!.Value).Select(g => new { Id = g.Key, Count = g.Count() }).ToDictionaryAsync(x => x.Id, ct);
        var resolved = await db.SupportTickets.AsNoTracking().Where(x => x.AssignedStaffId != null && (x.Status == "Resolved" || x.Status == "Closed")
                && x.ResolvedAt >= p.StartUtc && x.ResolvedAt < p.EndUtc)
            .GroupBy(x => x.AssignedStaffId!.Value).Select(g => new
            {
                Id = g.Key, Count = g.Count(),
                Average = g.Where(x => x.ResolvedAt >= x.CreatedAt).Average(x => (double?)(x.ResolvedAt!.Value - x.CreatedAt).TotalHours)
            }).ToDictionaryAsync(x => x.Id, ct);
        var ids = assigned.Keys.Concat(open.Keys).Concat(resolved.Keys).Distinct().ToArray();
        var names = await db.Users.AsNoTracking().Where(x => ids.Contains(x.Id)).Select(x => new { x.Id, x.FullName }).ToDictionaryAsync(x => x.Id, ct);
        return ids.Select(id => new StaffTicketReport(id, names.TryGetValue(id, out var user) ? user.FullName : $"Nhân viên #{id}",
                assigned.TryGetValue(id, out var a) ? a.Count : 0, open.TryGetValue(id, out var o) ? o.Count : 0,
                resolved.TryGetValue(id, out var r) ? r.Count : 0,
                resolved.TryGetValue(id, out var avg) && avg.Average.HasValue ? Math.Round((decimal)avg.Average.Value, 2) : null))
            .OrderByDescending(x => x.ResolvedInPeriod).ThenByDescending(x => x.OpenTickets).ThenBy(x => x.StaffId).ToList();
    }

    private sealed record DailyCount(DateTime Date, int Count);
    private sealed record DailyAmount(DateTime Date, decimal Amount);
}
