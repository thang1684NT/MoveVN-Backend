using Microsoft.EntityFrameworkCore;
using MoveVN.Application.Common;
using MoveVN.Infrastructure.Persistence;

namespace MoveVN.Infrastructure.Services;

public static class EmailQuotaReservations
{
    public static async Task<DateTime?> TryReserveAsync(AppDbContext db, long accountId, DateTime now, CancellationToken ct)
    {
        var nextReset = EmailAccountQuota.NextResetAt(now);
        var claimed = await db.EmailAccounts.Where(account => account.Id == accountId && account.IsActive
                && (account.DailyQuota <= 0 || account.QuotaResetAt <= now || account.SentToday < account.DailyQuota))
            .ExecuteUpdateAsync(setters => setters
                .SetProperty(account => account.SentToday, account => account.QuotaResetAt <= now ? 1 : account.SentToday + 1)
                .SetProperty(account => account.QuotaResetAt, account => account.QuotaResetAt <= now ? nextReset : account.QuotaResetAt)
                .SetProperty(account => account.UpdatedAt, now), ct);
        return claimed == 0 ? null : await db.EmailAccounts.AsNoTracking().Where(account => account.Id == accountId)
            .Select(account => (DateTime?)account.QuotaResetAt).SingleAsync(ct);
    }

    public static Task<int> ReleaseAsync(AppDbContext db, long accountId, DateTime quotaWindow, CancellationToken ct)
        => db.EmailAccounts.Where(account => account.Id == accountId && account.QuotaResetAt == quotaWindow && account.SentToday > 0)
            .ExecuteUpdateAsync(setters => setters.SetProperty(account => account.SentToday, account => account.SentToday - 1), ct);
}
