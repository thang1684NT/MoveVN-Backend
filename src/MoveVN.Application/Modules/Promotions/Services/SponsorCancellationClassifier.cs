using MoveVN.Domain.Enums;

namespace MoveVN.Application.Modules.Promotions.Services;

/// <summary>
/// Routes a booking cancellation to a sponsor-money handling category (D7 design).
/// Pure classification: VoidObligation cancels an UNPAID undertaking inside the
/// state machine; HoldForManualDecision stops for an approved D7 rule and never
/// moves money, never writes off debt, never debits a wallet by itself.
/// Paid amounts always route to manual review because D7 (clawback vs marketing
/// cost) is not approved.
/// </summary>
public static class SponsorCancellationClassifier
{
    public static string Classify(string? obligationStatus, decimal paidAmount, bool hasOpenDispute)
    {
        if (obligationStatus is null)
            return SponsorCancellationOutcome.NoAction;
        if (hasOpenDispute)
            return SponsorCancellationOutcome.HoldForManualDecision;

        return obligationStatus switch
        {
            SponsorObligationStatus.Cancelled => SponsorCancellationOutcome.NoAction,
            SponsorObligationStatus.Paid => SponsorCancellationOutcome.HoldForManualDecision,
            SponsorObligationStatus.RecoveryPending => SponsorCancellationOutcome.HoldForManualDecision,
            _ when paidAmount > 0m => SponsorCancellationOutcome.HoldForManualDecision,
            SponsorObligationStatus.Pending => SponsorCancellationOutcome.VoidObligation,
            SponsorObligationStatus.OnHold => SponsorCancellationOutcome.VoidObligation,
            SponsorObligationStatus.Eligible => SponsorCancellationOutcome.VoidObligation,
            _ => SponsorCancellationOutcome.HoldForManualDecision,
        };
    }
}
