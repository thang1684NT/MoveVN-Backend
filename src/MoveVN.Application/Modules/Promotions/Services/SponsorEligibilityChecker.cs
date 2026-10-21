using MoveVN.Domain.Enums;

namespace MoveVN.Application.Modules.Promotions.Services;

/// <summary>
/// Gate inputs for sponsor settlement eligibility (T1 design).
/// <c>EarmarkedCollected</c> is the verified, reconciled collection amount
/// attributable to the sponsor share under an approved D5 allocation rule —
/// this checker does NOT compute that attribution; it only caps against it.
/// <c>WaitingPeriod</c> is an explicit parameter: no default waiting time is
/// baked in because T1 (e.g. 48h) is not approved.
/// </summary>
public sealed record SponsorEligibilityInput(
    string BookingStatus,
    DateTime? CompletedAtUtc,
    DateTime NowUtc,
    TimeSpan WaitingPeriod,
    bool HasOpenDispute,
    decimal ObligatedRemaining,
    decimal EarmarkedCollected);

public sealed record SponsorEligibilityResult(
    bool IsEligible,
    decimal EligibleAmount,
    string Status,
    string Reason);

/// <summary>
/// Pure eligibility evaluation. Never authorizes spending: a positive result
/// means "may proceed to the funding gate", and the funding gate must still
/// confirm platform balance before any transfer.
/// </summary>
public static class SponsorEligibilityChecker
{
    public static SponsorEligibilityResult Evaluate(SponsorEligibilityInput input)
    {
        if (input.BookingStatus != "Completed")
            return new SponsorEligibilityResult(false, 0m, SponsorObligationStatus.Pending, "Booking chưa Completed.");

        if (input.HasOpenDispute)
            return new SponsorEligibilityResult(false, 0m, SponsorObligationStatus.OnHold, "Đang có tranh chấp mở.");

        if (!input.CompletedAtUtc.HasValue || input.NowUtc < input.CompletedAtUtc.Value + input.WaitingPeriod)
            return new SponsorEligibilityResult(false, 0m, SponsorObligationStatus.Pending, "Chưa đủ thời gian chờ quyết toán.");

        var remaining = Math.Max(input.ObligatedRemaining, 0m);
        var earmarked = Math.Max(input.EarmarkedCollected, 0m);
        var eligible = Math.Min(remaining, earmarked);
        if (eligible <= 0m)
            return new SponsorEligibilityResult(false, 0m, SponsorObligationStatus.Pending, "Không còn nghĩa vụ hoặc chưa có tiền thực thu đối ứng.");

        return new SponsorEligibilityResult(true, eligible, SponsorObligationStatus.Eligible, "Đủ điều kiện chuyển sang cổng funding.");
    }
}
