using Microsoft.EntityFrameworkCore;
using MoveVN.Application.Modules.AdminDashboard;
using MoveVN.Infrastructure.Persistence;

namespace MoveVN.Infrastructure.Persistence.Repositories;

public sealed class AdminDashboardRepository(AppDbContext context) : IAdminDashboardRepository
{
    private readonly AppDbContext _context = context;
    public async Task<object> GetStatsAsync(DateOnly? fromDate, DateOnly? toDate, CancellationToken ct)
    {
        var now = DateTime.UtcNow;
        var today = now.Date;
        var monthStart = new DateTime(now.Year, now.Month, 1, 0, 0, 0, DateTimeKind.Utc);
        var rangeStart = fromDate?.ToDateTime(TimeOnly.MinValue, DateTimeKind.Utc);
        var rangeEndExclusive = toDate?.AddDays(1).ToDateTime(TimeOnly.MinValue, DateTimeKind.Utc);
        var trendStart = rangeStart ?? today.AddDays(-13);
        var trendEnd = rangeEndExclusive ?? today.AddDays(1);
        var revenueTrendStart = rangeStart is null
            ? monthStart.AddMonths(-5)
            : new DateTime(rangeStart.Value.Year, rangeStart.Value.Month, 1, 0, 0, 0, DateTimeKind.Utc);
        var revenueTrendEnd = rangeEndExclusive ?? monthStart.AddMonths(1);

        var bookingQuery = _context.Bookings.AsNoTracking();
        if (rangeStart.HasValue)
        {
            bookingQuery = bookingQuery.Where(b => b.CreatedAt >= rangeStart && b.CreatedAt < rangeEndExclusive);
        }

        var completedBookingQuery = _context.Bookings.AsNoTracking().Where(b => b.Status == "Completed");
        if (rangeStart.HasValue)
        {
            completedBookingQuery = completedBookingQuery.Where(
                b => b.UpdatedAt >= rangeStart && b.UpdatedAt < rangeEndExclusive);
        }

        var completed = await completedBookingQuery.GroupBy(_ => 1).Select(g => new
        {
            Count = g.Count(), Revenue = g.Sum(b => (decimal?)b.PlatformFee) ?? 0,
            Value = g.Sum(b => (decimal?)b.TotalAmount) ?? 0,
            Deposit = g.Sum(b => (decimal?)b.DepositAmount) ?? 0
        }).FirstOrDefaultAsync(ct);
        var totalCompletedBookings = completed?.Count ?? 0;
        var totalRevenue = completed?.Revenue ?? 0;
        var totalBookingValue = completed?.Value ?? 0;
        var totalDeposit = completed?.Deposit ?? 0;

        var monthlyRevenue = totalRevenue;
        var monthlyBookingValue = totalBookingValue;
        if (!rangeStart.HasValue)
        {
            var monthly = await _context.Bookings.AsNoTracking()
                .Where(b => b.Status == "Completed" && b.UpdatedAt >= monthStart)
                .GroupBy(_ => 1).Select(g => new
                {
                    Revenue = g.Sum(b => (decimal?)b.PlatformFee) ?? 0,
                    Value = g.Sum(b => (decimal?)b.TotalAmount) ?? 0
                }).FirstOrDefaultAsync(ct);
            monthlyRevenue = monthly?.Revenue ?? 0;
            monthlyBookingValue = monthly?.Value ?? 0;
        }

        var withdrawals = await _context.WithdrawalRequests.AsNoTracking()
            .Where(w => w.Status == "Pending").GroupBy(_ => 1)
            .Select(g => new { Count = g.Count(), Amount = g.Sum(w => (decimal?)w.Amount) ?? 0 })
            .FirstOrDefaultAsync(ct);
        var pendingWithdrawalAmount = withdrawals?.Amount ?? 0;
        var pendingWithdrawalCount = withdrawals?.Count ?? 0;
        var users = await _context.Users.AsNoTracking().GroupBy(_ => 1)
            .Select(g => new { Total = g.Count(), Active = g.Count(u => u.Status == "Active"), Online = g.Count(u => u.IsOnline) })
            .FirstOrDefaultAsync(ct);
        var totalUsers = users?.Total ?? 0;
        var activeUsers = users?.Active ?? 0;
        var onlineUsers = users?.Online ?? 0;
        var openDisputes = await _context.Disputes.CountAsync(d => d.Status != "Resolved", ct);
        var disputeQuery = _context.Disputes.AsNoTracking();
        if (rangeStart.HasValue)
        {
            disputeQuery = disputeQuery.Where(d => d.CreatedAt >= rangeStart && d.CreatedAt < rangeEndExclusive);
        }
        var totalDisputes = await disputeQuery.CountAsync(ct);
        var supportTicketsOpen = await _context.SupportTickets.CountAsync(t => t.Status == "Open" || t.Status == "InProgress", ct);
        var unreadNotifications = await _context.Notifications.CountAsync(n => !n.IsRead, ct);
        var todayBookings = await bookingQuery.CountAsync(b => b.CreatedAt >= today, ct);

        var bookingStatusBreakdown = await bookingQuery
            .GroupBy(b => b.Status)
            .Select(g => new { Status = g.Key, Count = g.Count() })
            .OrderByDescending(x => x.Count)
            .ToListAsync(ct);

        var totalBookings = bookingStatusBreakdown.Sum(x => x.Count);
        var pendingBookings = bookingStatusBreakdown.Where(x => x.Status == "Pending").Sum(x => x.Count);
        var activeBookings = bookingStatusBreakdown.Where(x => x.Status == "Approved" || x.Status == "DepositPaid" || x.Status == "InProgress").Sum(x => x.Count);

        var vehicleStatusBreakdown = await _context.Vehicles
            .GroupBy(v => v.Status)
            .Select(g => new { Status = g.Key, Count = g.Count() })
            .OrderByDescending(x => x.Count)
            .ToListAsync(ct);

        var totalVehicles = vehicleStatusBreakdown.Sum(x => x.Count);
        var approvedVehicles = vehicleStatusBreakdown.Where(x => x.Status == "Approved").Sum(x => x.Count);
        var pendingVehicles = vehicleStatusBreakdown.Where(x => x.Status == "Pending").Sum(x => x.Count);

        var bookingTrendRaw = await _context.Bookings
            .Where(b => b.CreatedAt >= trendStart && b.CreatedAt < trendEnd)
            .GroupBy(b => b.CreatedAt.Date)
            .Select(g => new { Date = g.Key, Count = g.Count() })
            .ToListAsync(ct);

        var trendDayCount = (trendEnd.Date - trendStart.Date).Days;
        var bookingTrend = Enumerable.Range(0, trendDayCount)
            .Select(index =>
            {
                var date = trendStart.AddDays(index);
                return new
                {
                    Date = date.ToString("yyyy-MM-dd"),
                    Count = bookingTrendRaw.FirstOrDefault(x => x.Date == date)?.Count ?? 0
                };
            })
            .ToList();

        var revenueTrendRaw = await _context.Bookings
            .Where(b => b.Status == "Completed"
                && b.UpdatedAt >= revenueTrendStart
                && b.UpdatedAt < revenueTrendEnd)
            .GroupBy(b => new { b.UpdatedAt.Year, b.UpdatedAt.Month })
            .Select(g => new
            {
                g.Key.Year,
                g.Key.Month,
                Revenue = g.Sum(x => x.PlatformFee),
                BookingValue = g.Sum(x => x.TotalAmount)
            })
            .ToListAsync(ct);

        var revenueMonthCount = Math.Max(
            1,
            (revenueTrendEnd.Year - revenueTrendStart.Year) * 12
                + revenueTrendEnd.Month - revenueTrendStart.Month);
        var revenueTrend = Enumerable.Range(0, revenueMonthCount)
            .Select(index =>
            {
                var month = revenueTrendStart.AddMonths(index);
                var item = revenueTrendRaw.FirstOrDefault(x => x.Year == month.Year && x.Month == month.Month);
                return new
                {
                    Month = month.ToString("MM/yyyy"),
                    Revenue = item?.Revenue ?? 0,
                    BookingValue = item?.BookingValue ?? 0
                };
            })
            .ToList();

        var recentBookings = await bookingQuery
            .OrderByDescending(b => b.UpdatedAt)
            .Take(10)
            .Select(b => new
            {
                b.Id,
                b.BookingCode,
                b.Status,
                b.DepositAmount,
                b.PlatformFee,
                b.TotalAmount,
                b.UpdatedAt
            })
            .ToListAsync(ct);

        return new
        {
            TotalCompletedBookings = totalCompletedBookings,
            TotalRevenue = totalRevenue,
            TotalBookingValue = totalBookingValue,
            TotalDeposit = totalDeposit,
            PendingWithdrawalAmount = pendingWithdrawalAmount,
            PendingWithdrawalCount = pendingWithdrawalCount,
            TotalBookings = totalBookings,
            PendingBookings = pendingBookings,
            ActiveBookings = activeBookings,
            TodayBookings = todayBookings,
            MonthlyRevenue = monthlyRevenue,
            MonthlyBookingValue = monthlyBookingValue,
            TotalUsers = totalUsers,
            ActiveUsers = activeUsers,
            OnlineUsers = onlineUsers,
            TotalVehicles = totalVehicles,
            ApprovedVehicles = approvedVehicles,
            PendingVehicles = pendingVehicles,
            OpenDisputes = openDisputes,
            TotalDisputes = totalDisputes,
            DisputeRate = totalBookings == 0 ? 0 : Math.Round((decimal)totalDisputes / totalBookings * 100, 2),
            SupportTicketsOpen = supportTicketsOpen,
            UnreadNotifications = unreadNotifications,
            BookingStatusBreakdown = bookingStatusBreakdown,
            VehicleStatusBreakdown = vehicleStatusBreakdown,
            BookingTrend = bookingTrend,
            RevenueTrend = revenueTrend,
            RecentBookings = recentBookings,
            FromDate = fromDate?.ToString("yyyy-MM-dd"),
            ToDate = toDate?.ToString("yyyy-MM-dd"),
            IsFiltered = fromDate.HasValue
        };
    }
}
