namespace MoveVN.Application.Modules.Promotions.Services;

using System.Globalization;

public enum SponsorBudgetOutcome
{
    Allowed,
    ExceedsPerVoucherCap,
    ExceedsBudget,
    InvalidAmount,
}

public sealed record SponsorBudgetDecision(SponsorBudgetOutcome Outcome, string Reason);

/// <summary>
/// Pure budget/limit gate for platform-sponsored vouchers (D4-A).
/// Enforces, in order: non-negative amount, per-voucher cap (0 = unlimited),
/// and total-period budget (0 = unlimited). It does NOT check platform wallet
/// balance or approval — those are enforced by the caller/service.
/// </summary>
public static class SponsorBudgetGate
{
    public static SponsorBudgetDecision Evaluate(
        decimal requestedShare,
        decimal committedInPeriod,
        decimal budgetTotal,
        decimal perVoucherCap)
    {
        if (requestedShare < 0m)
            return new SponsorBudgetDecision(SponsorBudgetOutcome.InvalidAmount, "So tien tai tro khong duoc am.");

        if (perVoucherCap > 0m && requestedShare > perVoucherCap)
            return new SponsorBudgetDecision(
                SponsorBudgetOutcome.ExceedsPerVoucherCap,
                $"Phan san chiu {requestedShare:N0}d vuot tran moi voucher {perVoucherCap:N0}d.");

        if (budgetTotal > 0m && committedInPeriod + requestedShare > budgetTotal)
            return new SponsorBudgetDecision(
                SponsorBudgetOutcome.ExceedsBudget,
                $"Ngan sach tai tro con lai khong du: da cam ket {committedInPeriod:N0}d, can them {requestedShare:N0}d, ngan sach {budgetTotal:N0}d.");

        return new SponsorBudgetDecision(SponsorBudgetOutcome.Allowed, string.Empty);
    }

    /// <summary>Start (inclusive) of the budget period that contains <paramref name="nowUtc"/>.</summary>
    public static DateTime PeriodStart(DateTime nowUtc, int periodDays)
    {
        if (periodDays <= 0) periodDays = 1;
        var daysSinceEpoch = (int)Math.Floor((nowUtc.Date - DateTime.UnixEpoch).TotalDays);
        var periodIndex = daysSinceEpoch / periodDays;
        return DateTime.UnixEpoch.AddDays((long)periodIndex * periodDays);
    }

    /// <summary>Stable key of the budget period that contains <paramref name="nowUtc"/>.</summary>
    public static string PeriodKey(DateTime nowUtc, int periodDays)
        => PeriodStart(nowUtc, periodDays).ToString("yyyy-MM-dd", CultureInfo.InvariantCulture);
}
