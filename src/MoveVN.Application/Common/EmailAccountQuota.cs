using MoveVN.Domain.Entities;

namespace MoveVN.Application.Common;

public static class EmailAccountQuota
{
    public static DateTime NextResetAt(DateTime utcNow)
        => VietnamTime.StartOfDayUtc(VietnamTime.Date(utcNow).AddDays(1));

    public static bool IsQuotaCurrent(EmailAccount account, DateTime utcNow)
        => account.QuotaResetAt > utcNow;

    public static int UsedToday(EmailAccount account, DateTime utcNow)
        => IsQuotaCurrent(account, utcNow) ? account.SentToday : 0;

    public static bool HasAvailable(EmailAccount account, DateTime utcNow)
        => account.IsActive && (account.DailyQuota <= 0 || UsedToday(account, utcNow) < account.DailyQuota);

    public static int Remaining(EmailAccount account, DateTime utcNow)
    {
        if (account.DailyQuota <= 0)
        {
            // -1 = không giới hạn hạn mức.
            return -1;
        }

        return Math.Max(0, account.DailyQuota - UsedToday(account, utcNow));
    }

    public static void ResetIfNeeded(EmailAccount account, DateTime utcNow)
    {
        if (account.QuotaResetAt > utcNow)
        {
            return;
        }

        account.SentToday = 0;
        account.QuotaResetAt = NextResetAt(utcNow);
    }
}
