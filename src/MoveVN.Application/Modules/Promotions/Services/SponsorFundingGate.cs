using MoveVN.Application.Common.Exceptions;

namespace MoveVN.Application.Modules.Promotions.Services;

/// <summary>
/// Funding gate evaluated AFTER eligibility (D8 design).
/// Conservative full-or-hold semantics: proceeds only when the platform
/// balance covers the whole eligible unpaid amount. Partial payment and
/// auto top-up are NOT assumed — they need an approved D8 rule.
/// Never returns a negative amount and never marks anything as paid;
/// a Hold decision keeps the obligation payable later via retry/manual flow.
/// </summary>
public sealed record SponsorFundingDecision(
    SponsorFundingOutcome Outcome,
    decimal Amount,
    decimal Shortfall,
    string IdempotencyKey);

public enum SponsorFundingOutcome
{
    NothingDue,
    Proceed,
    HoldPending,
}

public static class SponsorFundingGate
{
    public static SponsorFundingDecision Evaluate(decimal eligibleUnpaid, decimal platformAvailable, string idempotencyKey)
    {
        if (eligibleUnpaid < 0m || platformAvailable < 0m)
            throw new ValidationException(["Số tiền không được âm."]);
        if (string.IsNullOrWhiteSpace(idempotencyKey))
            throw new ValidationException(["IdempotencyKey bắt buộc."]);

        if (eligibleUnpaid == 0m)
            return new SponsorFundingDecision(SponsorFundingOutcome.NothingDue, 0m, 0m, idempotencyKey.Trim());

        if (platformAvailable >= eligibleUnpaid)
            return new SponsorFundingDecision(SponsorFundingOutcome.Proceed, eligibleUnpaid, 0m, idempotencyKey.Trim());

        return new SponsorFundingDecision(
            SponsorFundingOutcome.HoldPending, 0m, eligibleUnpaid - platformAvailable, idempotencyKey.Trim());
    }
}
