using Microsoft.EntityFrameworkCore;
using MoveVN.Application.Common;
using MoveVN.Application.Modules.AdminDashboard;
using MoveVN.Infrastructure.Persistence;

namespace MoveVN.Infrastructure.Persistence.Repositories;

public sealed class AdminDashboardRepository(AppDbContext context, TimeProvider? clock = null) : IAdminDashboardRepository
{
    private readonly AppDbContext _context = context;
    public async Task<DashboardStatsResponse> GetStatsAsync(DateOnly? fromDate, DateOnly? toDate, bool promotionAllTime, CancellationToken ct)
    {
        var localToday = VietnamTime.Date((clock ?? TimeProvider.System).GetUtcNow().UtcDateTime);
        var today = VietnamTime.StartOfDayUtc(localToday);
        var localMonth = new DateOnly(localToday.Year, localToday.Month, 1);
        var monthStart = VietnamTime.StartOfDayUtc(localMonth);
        var rangeStart = fromDate.HasValue ? (DateTime?)VietnamTime.StartOfDayUtc(fromDate.Value) : null;
        var rangeEndExclusive = toDate.HasValue ? (DateTime?)VietnamTime.StartOfDayUtc(toDate.Value.AddDays(1)) : null;
        var trendStart = rangeStart ?? today.AddDays(-13);
        var trendEnd = rangeEndExclusive ?? today.AddDays(1);
        var firstRevenueMonth = fromDate.HasValue
            ? new DateOnly(fromDate.Value.Year, fromDate.Value.Month, 1) : localMonth.AddMonths(-5);
        var lastRevenueDate = toDate ?? localMonth.AddMonths(1).AddDays(-1);
        var revenueTrendStart = rangeStart ?? VietnamTime.StartOfDayUtc(firstRevenueMonth);
        var revenueTrendEnd = rangeEndExclusive ?? VietnamTime.StartOfDayUtc(localMonth.AddMonths(1));

        var bookingQuery = _context.Bookings.AsNoTracking();
        if (rangeStart.HasValue)
        {
            bookingQuery = bookingQuery.Where(b => b.CreatedAt >= rangeStart && b.CreatedAt < rangeEndExclusive);
        }

        var completedBookingQuery = _context.CompletedForDashboard();
        if (rangeStart.HasValue)
        {
            completedBookingQuery = completedBookingQuery.Where(
                b => b.CompletedAt >= rangeStart && b.CompletedAt < rangeEndExclusive);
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
            var monthEnd = VietnamTime.StartOfDayUtc(localMonth.AddMonths(1));
            var monthly = await _context.CompletedForDashboard()
                .Where(b => b.CompletedAt >= monthStart && b.CompletedAt < monthEnd)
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
        var tomorrow = today.AddDays(1);
        var todayBookings = await bookingQuery.CountAsync(b => b.CreatedAt >= today && b.CreatedAt < tomorrow, ct);

        var bookingStatusBreakdown = await bookingQuery
            .GroupBy(b => b.Status)
            .OrderByDescending(g => g.Count())
            .Select(g => new DashboardStatusCount(g.Key, g.Count()))
            .ToListAsync(ct);

        var totalBookings = bookingStatusBreakdown.Sum(x => x.Count);
        var pendingBookings = bookingStatusBreakdown.Where(x => x.Status == "Pending").Sum(x => x.Count);
        var activeBookings = bookingStatusBreakdown.Where(x => DashboardBookingQueries.ActiveStatuses.Contains(x.Status)).Sum(x => x.Count);

        var vehicleStatusBreakdown = await _context.Vehicles
            .GroupBy(v => v.Status)
            .OrderByDescending(g => g.Count())
            .Select(g => new DashboardStatusCount(g.Key, g.Count()))
            .ToListAsync(ct);

        var totalVehicles = vehicleStatusBreakdown.Sum(x => x.Count);
        var approvedVehicles = vehicleStatusBreakdown.Where(x => x.Status == "Approved").Sum(x => x.Count);
        var pendingVehicles = vehicleStatusBreakdown.Where(x => x.Status == "Pending").Sum(x => x.Count);

        var bookingTrendRaw = await _context.Bookings
            .Where(b => b.CreatedAt >= trendStart && b.CreatedAt < trendEnd)
            .GroupBy(b => b.CreatedAt.AddHours(7).Date)
            .Select(g => new { Date = g.Key, Count = g.Count() })
            .ToListAsync(ct);

        var trendDayCount = (trendEnd.Date - trendStart.Date).Days;
        var bookingTrend = Enumerable.Range(0, trendDayCount)
            .Select(index =>
            {
                var date = trendStart.AddHours(7).Date.AddDays(index);
                return new DashboardBookingTrend(date.ToString("yyyy-MM-dd"),
                    bookingTrendRaw.FirstOrDefault(x => x.Date == date)?.Count ?? 0);
            })
            .ToList();

        // Promotion analytics use the application date as the cohort date so the
        // overview, trend and campaign table all describe the selected period.
        // Released rows were cancelled/rejected and no longer consume a voucher.
        var promotionStart = trendStart;
        var promotionEnd = trendEnd;
        var promotionFirstPeriod = DateOnly.FromDateTime(trendStart.AddHours(7));
        var promotionGranularity = "Day";
        if (promotionAllTime && !fromDate.HasValue)
        {
            var earliestPromotionUsage = await _context.PromotionUsages.AsNoTracking()
                .Where(usage => !usage.IsReleased)
                .Select(usage => (DateTime?)usage.CreatedAt)
                .MinAsync(ct);
            promotionFirstPeriod = earliestPromotionUsage.HasValue
                ? new DateOnly(VietnamTime.Date(earliestPromotionUsage.Value).Year, VietnamTime.Date(earliestPromotionUsage.Value).Month, 1)
                : localMonth;
            promotionStart = VietnamTime.StartOfDayUtc(promotionFirstPeriod);
            promotionEnd = VietnamTime.StartOfDayUtc(localMonth.AddMonths(1));
            promotionGranularity = "Month";
        }

        var promotionUsageQuery =
            from usage in _context.PromotionUsages.AsNoTracking()
            join booking in _context.Bookings.AsNoTracking() on usage.BookingId equals booking.Id
            where !usage.IsReleased && usage.CreatedAt >= promotionStart && usage.CreatedAt < promotionEnd
            select new
            {
                Usage = usage,
                Date = usage.CreatedAt.AddHours(7).Date,
                IsCompleted = booking.Status == "Completed",
                IsHeld = booking.Status != "Completed" && booking.Status != "Cancelled" && booking.Status != "Rejected",
            };

        List<DashboardPromotionUsageTrend> promotionUsageTrend;
        if (promotionGranularity == "Month")
        {
            var promotionLastMonth = localMonth;
            var promotionUsageRaw = await promotionUsageQuery
                .GroupBy(x => new { Year = x.Usage.CreatedAt.AddHours(7).Year, Month = x.Usage.CreatedAt.AddHours(7).Month })
                .Select(g => new
                {
                    g.Key.Year,
                    g.Key.Month,
                    HeldUsageCount = g.Count(x => x.IsHeld),
                    CompletedUsageCount = g.Count(x => x.IsCompleted),
                    CompletedDiscountAmount = g.Sum(x => x.IsCompleted ? x.Usage.DiscountAmount : 0m),
                    CompletedSystemAmount = g.Sum(x => x.IsCompleted ? x.Usage.SystemPaidAmount : 0m),
                    CompletedOwnerAmount = g.Sum(x => x.IsCompleted ? x.Usage.OwnerPaidAmount : 0m),
                }).ToListAsync(ct);
            var monthCount = (promotionLastMonth.Year - promotionFirstPeriod.Year) * 12 + promotionLastMonth.Month - promotionFirstPeriod.Month + 1;
            promotionUsageTrend = Enumerable.Range(0, Math.Max(0, monthCount)).Select(index =>
            {
                var period = promotionFirstPeriod.AddMonths(index);
                var item = promotionUsageRaw.FirstOrDefault(x => x.Year == period.Year && x.Month == period.Month);
                return new DashboardPromotionUsageTrend(period.ToString("yyyy-MM"), "Month",
                    item?.HeldUsageCount ?? 0, item?.CompletedUsageCount ?? 0,
                    item?.CompletedDiscountAmount ?? 0, item?.CompletedSystemAmount ?? 0, item?.CompletedOwnerAmount ?? 0);
            }).ToList();
        }
        else
        {
            var promotionUsageRaw = await promotionUsageQuery
                .GroupBy(x => x.Date)
                .Select(g => new
                {
                    Date = g.Key,
                    HeldUsageCount = g.Count(x => x.IsHeld),
                    CompletedUsageCount = g.Count(x => x.IsCompleted),
                    CompletedDiscountAmount = g.Sum(x => x.IsCompleted ? x.Usage.DiscountAmount : 0m),
                    CompletedSystemAmount = g.Sum(x => x.IsCompleted ? x.Usage.SystemPaidAmount : 0m),
                    CompletedOwnerAmount = g.Sum(x => x.IsCompleted ? x.Usage.OwnerPaidAmount : 0m),
                }).ToListAsync(ct);
            var dayCount = (promotionEnd.Date - promotionStart.Date).Days;
            promotionUsageTrend = Enumerable.Range(0, Math.Max(0, dayCount)).Select(index =>
            {
                var date = promotionStart.AddDays(index).AddHours(7).Date;
                var item = promotionUsageRaw.FirstOrDefault(x => x.Date == date);
                return new DashboardPromotionUsageTrend(date.ToString("yyyy-MM-dd"), "Day",
                    item?.HeldUsageCount ?? 0, item?.CompletedUsageCount ?? 0,
                    item?.CompletedDiscountAmount ?? 0, item?.CompletedSystemAmount ?? 0, item?.CompletedOwnerAmount ?? 0);
            }).ToList();
        }

        var revenueTrendRaw = await _context.CompletedForDashboard()
            .Where(b => b.CompletedAt >= revenueTrendStart && b.CompletedAt < revenueTrendEnd)
            .GroupBy(b => new { b.CompletedAt!.Value.AddHours(7).Year, b.CompletedAt.Value.AddHours(7).Month })
            .Select(g => new
            {
                g.Key.Year,
                g.Key.Month,
                Revenue = g.Sum(x => x.PlatformFee),
                BookingValue = g.Sum(x => x.TotalAmount)
            })
            .ToListAsync(ct);

        var revenueMonthCount = (lastRevenueDate.Year - firstRevenueMonth.Year) * 12
            + lastRevenueDate.Month - firstRevenueMonth.Month + 1;
        var revenueTrend = Enumerable.Range(0, revenueMonthCount)
            .Select(index =>
            {
                var month = firstRevenueMonth.AddMonths(index);
                var item = revenueTrendRaw.FirstOrDefault(x => x.Year == month.Year && x.Month == month.Month);
                return new DashboardRevenueTrend(month.ToString("MM/yyyy"),
                    item?.Revenue ?? 0, item?.BookingValue ?? 0);
            })
            .ToList();

        var recentBookings = await bookingQuery
            .OrderByDescending(b => b.UpdatedAt)
            .Take(10)
            .Select(b => new DashboardRecentBooking(b.Id, b.BookingCode, b.Status,
                b.DepositAmount, b.PlatformFee, b.TotalAmount, b.UpdatedAt))
            .ToListAsync(ct);

        return new DashboardStatsResponse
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
            PromotionUsageTrend = promotionUsageTrend,
            RecentBookings = recentBookings,
            FromDate = fromDate?.ToString("yyyy-MM-dd"),
            ToDate = toDate?.ToString("yyyy-MM-dd"),
            IsFiltered = fromDate.HasValue
        };
    }
}
