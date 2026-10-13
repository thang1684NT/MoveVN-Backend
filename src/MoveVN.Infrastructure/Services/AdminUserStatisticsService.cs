using System.Globalization;
using Microsoft.EntityFrameworkCore;
using MoveVN.Application.Modules.Admin.DTOs;
using MoveVN.Application.Modules.Admin.Interfaces;
using MoveVN.Application.Modules.Reporting.DTOs;
using MoveVN.Infrastructure.Persistence;

namespace MoveVN.Infrastructure.Services;

public sealed class AdminUserStatisticsService(AppDbContext db, IUserDailyActivityReader activity)
    : IAdminUserStatisticsService
{
    public async Task<AdminUserStatisticsResponse> GetAsync(ReportPeriod period, string? role, CancellationToken ct = default)
    {
        var query = db.Users.AsNoTracking().Where(user => !db.UserRoles
            .Join(db.Roles, userRole => userRole.RoleId, userRoleName => userRoleName.Id,
                (userRole, userRoleName) => new { userRole.UserId, userRoleName.Name })
            .Any(row => row.UserId == user.Id && row.Name == "Admin"));

        if (!string.IsNullOrWhiteSpace(role))
        {
            query = query.Where(user => db.UserRoles
                .Join(db.Roles, userRole => userRole.RoleId, userRoleName => userRoleName.Id,
                    (userRole, userRoleName) => new { userRole.UserId, userRoleName.Name })
                .Any(row => row.UserId == user.Id && row.Name == role));
        }

        var totalUsers = await query.CountAsync(ct);
        var onlineUsers = await query.CountAsync(user => user.IsOnline, ct);
        var newQuery = query.Where(user => user.CreatedAt >= period.StartUtc && user.CreatedAt < period.EndUtc);
        var newUsers = await newQuery.CountAsync(ct);
        var newDaily = await newQuery.GroupBy(user => user.CreatedAt.AddHours(7).Date)
            .Select(group => new { Day = group.Key, Count = group.Count() }).ToListAsync(ct);
        var newByBucket = newDaily.GroupBy(row => period.Bucket(DateOnly.FromDateTime(row.Day)))
            .ToDictionary(group => group.Key, group => group.Sum(row => row.Count));

        var snapshot = await activity.ReadAsync(period.FromDate, period.ToDate, ct);
        var activeByBucket = new Dictionary<DateOnly, HashSet<long>>();
        var activeInPeriod = new HashSet<long>();
        if (snapshot.Available)
        {
            var eligibleIds = (await query.Select(user => user.Id).ToListAsync(ct)).ToHashSet();
            foreach (var fact in snapshot.Facts)
            {
                if (fact.Day < period.FromDate || fact.Day > period.ToDate || !eligibleIds.Contains(fact.UserId)) continue;
                activeInPeriod.Add(fact.UserId);
                var bucket = period.Bucket(fact.Day);
                if (!activeByBucket.TryGetValue(bucket, out var ids)) activeByBucket[bucket] = ids = [];
                ids.Add(fact.UserId);
            }
        }

        var coverageFrom = snapshot.Available ? snapshot.CoverageFrom : null;
        var points = Enumerable.Range(0, period.Days)
            .Select(index => period.Bucket(period.FromDate.AddDays(index)))
            .Distinct()
            .Select(bucket => new AdminUserStatisticsPoint(
                bucket.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture),
                newByBucket.GetValueOrDefault(bucket),
                coverageFrom.HasValue && Max(bucket, period.FromDate) >= coverageFrom.Value
                    ? activeByBucket.GetValueOrDefault(bucket)?.Count ?? 0
                    : null))
            .ToList();

        return new(
            period.FromDate.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture),
            period.ToDate.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture),
            period.Granularity,
            role,
            totalUsers,
            newUsers,
            onlineUsers,
            coverageFrom.HasValue && period.FromDate >= coverageFrom.Value ? activeInPeriod.Count : null,
            coverageFrom?.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture),
            points);
    }

    private static DateOnly Max(DateOnly a, DateOnly b) => a > b ? a : b;
}
