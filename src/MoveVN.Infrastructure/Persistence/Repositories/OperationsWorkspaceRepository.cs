using Microsoft.EntityFrameworkCore;
using MoveVN.Application.Common;
using MoveVN.Application.Modules.AdminDashboard;
using MoveVN.Domain.Entities;

namespace MoveVN.Infrastructure.Persistence.Repositories;

public sealed class OperationsWorkspaceRepository(AppDbContext db, TimeProvider clock) : IOperationsWorkspaceRepository
{
    private const int QueueLimit = 12;
    private const int ActivityLimit = 16;

    public async Task<OperationsWorkspace> GetAsync(long userId, bool isAdmin, string scope, CancellationToken ct)
    {
        var now = clock.GetUtcNow().UtcDateTime;
        var today = VietnamTime.Date(now);
        var start = VietnamTime.StartOfDayUtc(today.AddDays(-13));
        var end = VietnamTime.StartOfDayUtc(today.AddDays(1));
        var metricTrendStart = VietnamTime.StartOfDayUtc(today.AddDays(-6));
        var trendDays = Enumerable.Range(0, 7).Select(i => today.AddDays(i - 6)).ToArray();

        var visibleDisputes = db.Disputes.AsNoTracking();
        if (!isAdmin)
            visibleDisputes = visibleDisputes.Where(d => !d.AdminManaged && d.EscalatedAt == null && d.Status != "Escalated");

        var tickets = db.SupportTickets.AsNoTracking().Where(t => t.Status == "Open" || t.Status == "InProgress");
        var disputes = visibleDisputes.Where(d => d.Status != "Resolved");
        var violationQuery = db.ViolationReports.AsNoTracking().Where(x => x.Status == "Open" || x.Status == "InReview");
        if (scope == "mine")
        {
            tickets = tickets.Where(t => t.AssignedStaffId == userId);
            disputes = disputes.Where(d => d.AssignedStaffId == userId);
            violationQuery = violationQuery.Where(x => x.AssignedTo == userId);
        }
        else if (scope == "unassigned")
        {
            tickets = tickets.Where(t => t.AssignedStaffId == null);
            disputes = disputes.Where(d => d.AssignedStaffId == null);
            violationQuery = violationQuery.Where(x => x.AssignedTo == null && x.Status == "Open");
        }

        var support = from ticket in tickets
                      join cycle in db.SupportSlaCycles.AsNoTracking().Where(x => x.ResolvedAt == null)
                          on ticket.Id equals cycle.TicketId into cycles
                      from cycle in cycles.DefaultIfEmpty()
                      let due = cycle == null ? (DateTime?)null :
                          cycle.FirstResponseAt == null && cycle.ResponseDueAt < cycle.ResolutionDueAt
                              ? cycle.ResponseDueAt : cycle.ResolutionDueAt
                      let warning = cycle == null ? 0 : cycle.WarningMinutes
                      select new { Ticket = ticket, Due = due, Warning = warning };

        var overdue = await support.CountAsync(x => x.Due < now, ct);
        var supportItems = await support
            .OrderByDescending(x => x.Due < now).ThenByDescending(x => x.Ticket.Priority == "Urgent")
            .ThenByDescending(x => x.Due.HasValue && x.Due.Value.AddMinutes(-x.Warning) <= now)
            .ThenByDescending(x => x.Ticket.Priority == "High")
            .ThenBy(x => x.Due ?? x.Ticket.CreatedAt).ThenBy(x => x.Ticket.Id).Take(QueueLimit)
            .Select(x => new OperationsTask(x.Ticket.Id, x.Ticket.TicketNumber, x.Ticket.Status, x.Ticket.CreatedAt,
                x.Ticket.Priority, x.Due, x.Due < now ? "overdue" :
                    x.Due.HasValue && x.Due.Value.AddMinutes(-x.Warning) <= now ? "dueSoon" : null))
            .ToListAsync(ct);
        var supportDaily = await tickets.Where(x => x.CreatedAt >= metricTrendStart && x.CreatedAt < end)
            .GroupBy(x => x.CreatedAt.AddHours(7).Date).Select(g => new { Day = g.Key, Count = g.Count() })
            .ToDictionaryAsync(x => DateOnly.FromDateTime(x.Day), x => x.Count, ct);
        var overdueDaily = await support.Where(x => x.Due < now && x.Due >= metricTrendStart && x.Due < end)
            .GroupBy(x => x.Due!.Value.AddHours(7).Date).Select(g => new { Day = g.Key, Count = g.Count() })
            .ToDictionaryAsync(x => DateOnly.FromDateTime(x.Day), x => x.Count, ct);

        var vehicleQueue = db.Vehicles.AsNoTracking().Where(v => v.Status == VehicleStatus.Pending);
        var vehicleItems = await vehicleQueue.OrderBy(v => v.CreatedAt).ThenBy(v => v.Id).Take(QueueLimit)
            .Select(v => new OperationsTask(v.Id, v.Brand.Name + " " + v.Model.Name, v.Status, v.CreatedAt, "Normal", null, null))
            .ToListAsync(ct);

        var pendingDocumentStatuses = new[] { MoveVN.Domain.Enums.VehicleDocumentVerificationStatus.Pending,
            MoveVN.Domain.Enums.VehicleDocumentVerificationStatus.ManualReview, MoveVN.Domain.Enums.VehicleDocumentVerificationStatus.NeedMoreInfo };
        var documentQueue = from document in db.VehicleDocuments.AsNoTracking()
                            join vehicle in db.Vehicles.AsNoTracking() on document.VehicleId equals vehicle.Id
                            where document.IsCurrent && document.DeletedAt == null && pendingDocumentStatuses.Contains(document.VerificationStatus)
                            orderby document.CreatedAt, document.Id
                            select new OperationsTask(vehicle.Id, vehicle.Brand.Name + " " + vehicle.Model.Name + " · " + document.DocType,
                                document.VerificationStatus.ToString(), document.CreatedAt, "Normal", null, null);
        var documentItems = await documentQueue.Take(QueueLimit).ToListAsync(ct);
        var documentDaily = await db.VehicleDocuments.AsNoTracking()
            .Where(x => x.CreatedAt >= metricTrendStart && x.CreatedAt < end && x.IsCurrent && x.DeletedAt == null
                && pendingDocumentStatuses.Contains(x.VerificationStatus))
            .GroupBy(x => x.CreatedAt.AddHours(7).Date).Select(g => new { Day = g.Key, Count = g.Count() })
            .ToDictionaryAsync(x => DateOnly.FromDateTime(x.Day), x => x.Count, ct);

        var driverLicenseQueue = db.VerificationRequests.AsNoTracking().Where(x => x.Type == "DriverLicense"
            && (x.Status == "Pending" || x.Status == "Processing") && x.DeletedAt == null);
        var driverLicenseItems = await driverLicenseQueue.OrderBy(x => x.CreatedAt).ThenBy(x => x.Id).Take(QueueLimit)
            .Select(x => new OperationsTask(x.Id, "", x.Status, x.CreatedAt)).ToListAsync(ct);
        var driverLicenseDaily = await driverLicenseQueue.Where(x => x.CreatedAt >= metricTrendStart && x.CreatedAt < end)
            .GroupBy(x => x.CreatedAt.AddHours(7).Date).Select(g => new { Day = g.Key, Count = g.Count() })
            .ToDictionaryAsync(x => DateOnly.FromDateTime(x.Day), x => x.Count, ct);
        var nationalIdQueue = db.VerificationRequests.AsNoTracking().Where(x => x.Type == "NationalId"
            && (x.Status == "Pending" || x.Status == "Processing") && x.DeletedAt == null);
        var nationalIdItems = await nationalIdQueue.OrderBy(x => x.CreatedAt).ThenBy(x => x.Id).Take(QueueLimit)
            .Select(x => new OperationsTask(x.Id, "", x.Status, x.CreatedAt)).ToListAsync(ct);
        var nationalIdDaily = await nationalIdQueue.Where(x => x.CreatedAt >= metricTrendStart && x.CreatedAt < end)
            .GroupBy(x => x.CreatedAt.AddHours(7).Date).Select(g => new { Day = g.Key, Count = g.Count() })
            .ToDictionaryAsync(x => DateOnly.FromDateTime(x.Day), x => x.Count, ct);
        var withdrawalQueue = db.WithdrawalRequests.AsNoTracking().Where(x => x.Status == "Pending");
        var withdrawalItems = await withdrawalQueue.OrderBy(x => x.CreatedAt).ThenBy(x => x.Id).Take(QueueLimit)
            .Select(x => new OperationsTask(x.Id, "", x.Status, x.CreatedAt)).ToListAsync(ct);
        var withdrawalDaily = await withdrawalQueue.Where(x => x.CreatedAt >= metricTrendStart && x.CreatedAt < end)
            .GroupBy(x => x.CreatedAt.AddHours(7).Date).Select(g => new { Day = g.Key, Count = g.Count() })
            .ToDictionaryAsync(x => DateOnly.FromDateTime(x.Day), x => x.Count, ct);
        var violationItems = await violationQuery.OrderByDescending(x => x.Status == "Open").ThenBy(x => x.CreatedAt)
            .ThenBy(x => x.Id).Take(QueueLimit)
            .Select(x => new OperationsTask(0, x.TargetLabel, x.Status, x.CreatedAt, x.Status == "Open" ? "High" : "Normal", null, null, x.Id.ToString()))
            .ToListAsync(ct);
        var violationDaily = await violationQuery.Where(x => x.CreatedAt >= metricTrendStart && x.CreatedAt < end)
            .GroupBy(x => x.CreatedAt.AddHours(7).Date).Select(g => new { Day = g.Key, Count = g.Count() })
            .ToDictionaryAsync(x => DateOnly.FromDateTime(x.Day), x => x.Count, ct);

        var bookingQueue = db.Bookings.AsNoTracking().Where(b => b.Status == "Returning" ||
            b.Status == "InProgress" && b.EndDate < now ||
            b.Status == "DepositPaid" && b.StartDate < now.AddHours(24));
        var bookingItems = await bookingQueue.OrderByDescending(b => b.Status == "InProgress")
            .ThenBy(b => b.Status == "DepositPaid" ? b.StartDate : b.EndDate).ThenBy(b => b.Id).Take(QueueLimit)
            .Select(b => new OperationsTask(b.Id, b.BookingCode, b.Status, b.CreatedAt,
                b.Status == "InProgress" ? "High" : "Normal", b.Status == "DepositPaid" ? b.StartDate : b.EndDate, null))
            .ToListAsync(ct);
        var bookingQueueDaily = await bookingQueue.Where(x => x.CreatedAt >= metricTrendStart && x.CreatedAt < end)
            .GroupBy(x => x.CreatedAt.AddHours(7).Date).Select(g => new { Day = g.Key, Count = g.Count() })
            .ToDictionaryAsync(x => DateOnly.FromDateTime(x.Day), x => x.Count, ct);

        var disputeItems = await disputes.OrderByDescending(d => d.Status == "Escalated").ThenBy(d => d.CreatedAt)
            .ThenBy(d => d.Id).Take(QueueLimit)
            .Select(d => new OperationsTask(d.Id, "", d.Status, d.CreatedAt, d.Status == "Escalated" ? "Urgent" : "Normal", null, null))
            .ToListAsync(ct);
        var disputeDaily = await disputes.Where(x => x.CreatedAt >= metricTrendStart && x.CreatedAt < end)
            .GroupBy(x => x.CreatedAt.AddHours(7).Date).Select(g => new { Day = g.Key, Count = g.Count() })
            .ToDictionaryAsync(x => DateOnly.FromDateTime(x.Day), x => x.Count, ct);

        var vehicleDaily = await vehicleQueue.Where(x => x.CreatedAt >= metricTrendStart && x.CreatedAt < end)
            .GroupBy(x => x.CreatedAt.AddHours(7).Date).Select(g => new { Day = g.Key, Count = g.Count() })
            .ToDictionaryAsync(x => DateOnly.FromDateTime(x.Day), x => x.Count, ct);
        var supportTrend = BuildTrend(trendDays, supportDaily);
        var overdueTrend = BuildTrend(trendDays, overdueDaily);

        var queues = new List<OperationsQueue>
        {
            new("support", await tickets.CountAsync(ct), supportItems, supportTrend),
            new("vehicles", await vehicleQueue.CountAsync(ct), vehicleItems, BuildTrend(trendDays, vehicleDaily)),
            new("documents", await db.VehicleDocuments.CountAsync(x => x.IsCurrent && x.DeletedAt == null && pendingDocumentStatuses.Contains(x.VerificationStatus), ct), documentItems, BuildTrend(trendDays, documentDaily)),
            new("licenses", await driverLicenseQueue.CountAsync(ct), driverLicenseItems, BuildTrend(trendDays, driverLicenseDaily)),
            new("identity", await nationalIdQueue.CountAsync(ct), nationalIdItems, BuildTrend(trendDays, nationalIdDaily)),
            new("bookings", await bookingQueue.CountAsync(ct), bookingItems, BuildTrend(trendDays, bookingQueueDaily)),
            new("disputes", await disputes.CountAsync(ct), disputeItems, BuildTrend(trendDays, disputeDaily)),
            new("violations", await violationQuery.CountAsync(ct), violationItems, BuildTrend(trendDays, violationDaily)),
            new("withdrawals", await withdrawalQueue.CountAsync(ct), withdrawalItems, BuildTrend(trendDays, withdrawalDaily))
        };

        var recentBookings = db.Bookings.AsNoTracking().Where(b => b.CreatedAt >= start && b.CreatedAt < end);
        var daily = await recentBookings.GroupBy(b => b.CreatedAt.AddHours(7).Date)
            .Select(g => new { Day = g.Key, Count = g.Count() }).ToDictionaryAsync(x => DateOnly.FromDateTime(x.Day), x => x.Count, ct);
        var statuses = await recentBookings.GroupBy(b => b.Status).OrderByDescending(g => g.Count()).ThenBy(g => g.Key)
            .Select(g => new DashboardStatusCount(g.Key, g.Count())).ToListAsync(ct);
        var days = Enumerable.Range(0, 14).Select(i => today.AddDays(i - 13)).ToArray();
        var trend = days.Select(d => new DashboardBookingTrend(d.ToString("yyyy-MM-dd"), daily.GetValueOrDefault(d))).ToArray();

        OperationsRevenuePoint[]? revenueTrend = null;
        if (isAdmin)
        {
            var revenue = await db.CompletedForDashboard().Where(b => b.CompletedAt >= start && b.CompletedAt < end)
                .GroupBy(b => b.CompletedAt!.Value.AddHours(7).Date)
                .Select(g => new { Day = g.Key, Revenue = g.Sum(b => b.PlatformFee) })
                .ToDictionaryAsync(x => DateOnly.FromDateTime(x.Day), x => x.Revenue, ct);
            revenueTrend = days.Select(d => new OperationsRevenuePoint(d.ToString("yyyy-MM-dd"), revenue.GetValueOrDefault(d))).ToArray();
        }

        var activity = await GetActivityAsync(visibleDisputes, start, ct);
        return new(now, overdue, daily.GetValueOrDefault(today), queues, activity, trend, overdueTrend, statuses, revenueTrend);
    }

    private static DashboardBookingTrend[] BuildTrend(DateOnly[] days, IReadOnlyDictionary<DateOnly, int> counts)
        => days.Select(day => new DashboardBookingTrend(day.ToString("yyyy-MM-dd"), counts.GetValueOrDefault(day))).ToArray();

    private async Task<OperationsActivity[]> GetActivityAsync(IQueryable<Dispute> disputes, DateTime start, CancellationToken ct)
    {
        // Use recorded timestamps and booking status history so reconnecting clients get the same feed.
        var tickets = await db.SupportTickets.AsNoTracking().Where(t => t.CreatedAt >= start)
            .OrderByDescending(t => t.CreatedAt).ThenByDescending(t => t.Id).Take(ActivityLimit)
            .Select(t => new OperationsActivity("support", t.Id, t.TicketNumber, "created", null, t.CreatedAt)).ToListAsync(ct);
        var resolvedTickets = await db.SupportTickets.AsNoTracking().Where(t => t.ResolvedAt >= start)
            .OrderByDescending(t => t.ResolvedAt).ThenByDescending(t => t.Id).Take(ActivityLimit)
            .Select(t => new OperationsActivity("support", t.Id, t.TicketNumber, "status", t.Status, t.ResolvedAt!.Value)).ToListAsync(ct);
        var messages = await (from message in db.TicketMessages.AsNoTracking()
                              join ticket in db.SupportTickets.AsNoTracking() on message.TicketId equals ticket.Id
                              where message.CreatedAt >= start
                              orderby message.CreatedAt descending, message.Id descending
                              select new OperationsActivity("support", ticket.Id, ticket.TicketNumber, "updated", null, message.CreatedAt))
            .Take(ActivityLimit).ToListAsync(ct);
        var vehicles = await db.Vehicles.AsNoTracking().Where(v => v.CreatedAt >= start)
            .OrderByDescending(v => v.CreatedAt).ThenByDescending(v => v.Id).Take(ActivityLimit)
            .Select(v => new OperationsActivity("vehicles", v.Id, v.Brand.Name + " " + v.Model.Name, "created", null, v.CreatedAt)).ToListAsync(ct);
        var documents = await (from document in db.VehicleDocuments.AsNoTracking()
                               join vehicle in db.Vehicles.AsNoTracking() on document.VehicleId equals vehicle.Id
                               where document.CreatedAt >= start && document.IsCurrent && document.DeletedAt == null
                               orderby document.CreatedAt descending, document.Id descending
                               select new OperationsActivity("documents", vehicle.Id, vehicle.Brand.Name + " " + vehicle.Model.Name + " · " + document.DocType,
                                   "created", null, document.CreatedAt))
            .Take(ActivityLimit).ToListAsync(ct);
        var updatedDocuments = await (from document in db.VehicleDocuments.AsNoTracking()
                                      join vehicle in db.Vehicles.AsNoTracking() on document.VehicleId equals vehicle.Id
                                      where document.ProcessedAt >= start && document.IsCurrent && document.DeletedAt == null
                                      orderby document.ProcessedAt descending, document.Id descending
                                      select new OperationsActivity("documents", vehicle.Id, vehicle.Brand.Name + " " + vehicle.Model.Name + " · " + document.DocType,
                                          "status", document.VerificationStatus.ToString(), document.ProcessedAt!.Value))
            .Take(ActivityLimit).ToListAsync(ct);
        var createdLicenses = await db.VerificationRequests.AsNoTracking().Where(x => x.Type == "DriverLicense" && x.CreatedAt >= start && x.DeletedAt == null)
            .OrderByDescending(x => x.CreatedAt).ThenByDescending(x => x.Id).Take(ActivityLimit)
            .Select(x => new OperationsActivity("licenses", x.Id, "", "created", null, x.CreatedAt)).ToListAsync(ct);
        var updatedLicenses = await db.VerificationRequests.AsNoTracking().Where(x => x.Type == "DriverLicense" && x.DeletedAt == null
            && ((x.ReviewedAt != null && x.ReviewedAt >= start) || (x.ProcessedAt != null && x.ProcessedAt >= start)))
            .OrderByDescending(x => x.ReviewedAt ?? x.ProcessedAt).ThenByDescending(x => x.Id).Take(ActivityLimit)
            .Select(x => new OperationsActivity("licenses", x.Id, "", "status", x.Status, (x.ReviewedAt ?? x.ProcessedAt)!.Value)).ToListAsync(ct);
        var createdIdentities = await db.VerificationRequests.AsNoTracking().Where(x => x.Type == "NationalId" && x.CreatedAt >= start && x.DeletedAt == null)
            .OrderByDescending(x => x.CreatedAt).ThenByDescending(x => x.Id).Take(ActivityLimit)
            .Select(x => new OperationsActivity("identity", x.Id, "", "created", null, x.CreatedAt)).ToListAsync(ct);
        var updatedIdentities = await db.VerificationRequests.AsNoTracking().Where(x => x.Type == "NationalId" && x.DeletedAt == null
            && ((x.ReviewedAt != null && x.ReviewedAt >= start) || (x.ProcessedAt != null && x.ProcessedAt >= start)))
            .OrderByDescending(x => x.ReviewedAt ?? x.ProcessedAt).ThenByDescending(x => x.Id).Take(ActivityLimit)
            .Select(x => new OperationsActivity("identity", x.Id, "", "status", x.Status, (x.ReviewedAt ?? x.ProcessedAt)!.Value)).ToListAsync(ct);
        var withdrawalCreated = await db.WithdrawalRequests.AsNoTracking().Where(x => x.CreatedAt >= start)
            .OrderByDescending(x => x.CreatedAt).ThenByDescending(x => x.Id).Take(ActivityLimit)
            .Select(x => new OperationsActivity("withdrawals", x.Id, "", "created", null, x.CreatedAt)).ToListAsync(ct);
        var withdrawalProcessed = await db.WithdrawalRequests.AsNoTracking().Where(x => x.ProcessedAt >= start)
            .OrderByDescending(x => x.ProcessedAt).ThenByDescending(x => x.Id).Take(ActivityLimit)
            .Select(x => new OperationsActivity("withdrawals", x.Id, "", "status", x.Status, x.ProcessedAt!.Value)).ToListAsync(ct);
        var approvedVehicles = await db.Vehicles.AsNoTracking().Where(v => v.Status == VehicleStatus.Approved && v.ApprovedAt >= start)
            .OrderByDescending(v => v.ApprovedAt).ThenByDescending(v => v.Id).Take(ActivityLimit)
            .Select(v => new OperationsActivity("vehicles", v.Id, v.Brand.Name + " " + v.Model.Name, "status", v.Status, v.ApprovedAt!.Value)).ToListAsync(ct);
        var bookings = await (from history in db.BookingStatusHistory.AsNoTracking()
                              join booking in db.Bookings.AsNoTracking() on history.BookingId equals booking.Id
                              where history.CreatedAt >= start && history.ToStatus != history.FromStatus
                              orderby history.CreatedAt descending, history.Id descending
                              select new OperationsActivity("bookings", booking.Id, booking.BookingCode,
                                  history.FromStatus == null ? "created" : "status", history.ToStatus, history.CreatedAt))
            .Take(ActivityLimit).ToListAsync(ct);
        var disputeItems = await disputes.Where(d => d.UpdatedAt >= start).OrderByDescending(d => d.UpdatedAt)
            .ThenByDescending(d => d.Id).Take(ActivityLimit)
            .Select(d => new OperationsActivity("disputes", d.Id, "", d.UpdatedAt == d.CreatedAt ? "created" : "status", d.Status, d.UpdatedAt))
            .ToListAsync(ct);
        var violations = await db.ViolationReports.AsNoTracking().Where(x => x.UpdatedAt >= start)
            .OrderByDescending(x => x.UpdatedAt).ThenByDescending(x => x.Id).Take(ActivityLimit)
            .Select(x => new OperationsActivity("violations", 0, x.TargetLabel, x.UpdatedAt == x.CreatedAt ? "created" : "status", x.Status, x.UpdatedAt, x.Id.ToString()))
            .ToListAsync(ct);

        return tickets.Concat(resolvedTickets).Concat(messages).Concat(vehicles).Concat(documents).Concat(updatedDocuments)
            .Concat(createdLicenses).Concat(updatedLicenses).Concat(createdIdentities).Concat(updatedIdentities)
            .Concat(withdrawalCreated).Concat(withdrawalProcessed).Concat(approvedVehicles).Concat(bookings).Concat(disputeItems).Concat(violations)
            .Distinct().OrderByDescending(x => x.At).ThenBy(x => x.Kind).ThenByDescending(x => x.Id)
            .Take(ActivityLimit).ToArray();
    }
}
