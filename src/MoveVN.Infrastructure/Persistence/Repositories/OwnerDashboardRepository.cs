using Microsoft.EntityFrameworkCore;
using MoveVN.Application.Common;
using MoveVN.Application.Modules.Owner.DTOs;
using MoveVN.Application.Modules.Owner.Interfaces;

namespace MoveVN.Infrastructure.Persistence.Repositories;

public sealed class OwnerDashboardRepository(AppDbContext db, TimeProvider? clock = null) : IOwnerDashboardRepository
{
    public async Task<OwnerDashboardStats> GetStatsAsync(long ownerId, CancellationToken ct = default)
    {
        var today = VietnamTime.Date((clock ?? TimeProvider.System).GetUtcNow().UtcDateTime);
        var monthStart = new DateOnly(today.Year, today.Month, 1);
        var firstMonth = monthStart.AddMonths(-5);
        var start = VietnamTime.StartOfDayUtc(firstMonth);
        var end = VietnamTime.StartOfDayUtc(monthStart.AddMonths(1));
        var bookings = db.Bookings.AsNoTracking().Where(b => b.OwnerId == ownerId);
        var statuses = await bookings.GroupBy(b => b.Status)
            .Select(g => new { Status = g.Key, Count = g.Count() }).ToListAsync(ct);
        var total = statuses.Sum(s => s.Count);
        var completed = statuses.Where(s => s.Status == "Completed").Sum(s => s.Count);
        var pending = statuses.Where(s => s.Status == "Pending").Sum(s => s.Count);
        var active = statuses.Where(s => DashboardBookingQueries.ActiveStatuses.Contains(s.Status)).Sum(s => s.Count);
        var completedQuery = db.CompletedForDashboard(ownerId);
        var totalValue = await completedQuery.SumAsync(b => (decimal?)b.TotalAmount, ct) ?? 0;
        var trend = await completedQuery.Where(b => b.CompletedAt >= start && b.CompletedAt < end)
            .GroupBy(b => new { b.CompletedAt!.Value.AddHours(7).Year, b.CompletedAt.Value.AddHours(7).Month })
            .Select(g => new { g.Key.Year, g.Key.Month, Value = g.Sum(b => b.TotalAmount) }).ToListAsync(ct);
        var vehicles = await db.Vehicles.AsNoTracking().Where(v => v.OwnerId == ownerId).GroupBy(_ => 1)
            .Select(g => new { Total = g.Count(), Approved = g.Count(v => v.Status == "Approved") }).FirstOrDefaultAsync(ct);
        var recent = await bookings.OrderByDescending(b => b.UpdatedAt).ThenByDescending(b => b.Id).Take(5)
            .Select(b => new OwnerDashboardBooking(b.Id, b.BookingCode, b.StartDate, b.EndDate,
                b.TotalAmount, b.Status, b.UpdatedAt)).ToListAsync(ct);

        return new OwnerDashboardStats
        {
            TotalRevenue = totalValue, TotalBookings = total, CompletedCount = completed,
            ActiveCount = active, PendingCount = pending, OtherCount = total - completed - active - pending,
            TotalVehicles = vehicles?.Total ?? 0, ApprovedVehicles = vehicles?.Approved ?? 0,
            MonthlyRevenue = Enumerable.Range(0, 6).Select(index =>
            {
                var month = firstMonth.AddMonths(index);
                return new OwnerDashboardMonth(month.ToString("yyyy-MM"), $"T{month.Month}",
                    trend.FirstOrDefault(x => x.Year == month.Year && x.Month == month.Month)?.Value ?? 0);
            }).ToList(),
            RecentBookings = recent
        };
    }
}
