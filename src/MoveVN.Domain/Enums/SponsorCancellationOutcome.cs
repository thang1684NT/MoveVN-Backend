namespace MoveVN.Domain.Enums;

// Classification of what a booking cancellation means for sponsor money.
// This is a routing decision, not a financial side effect: HoldForManualDecision
// never moves money and never writes off debt — it requires an approved D7 rule.
public static class SponsorCancellationOutcome
{
    public const string NoAction = "NoAction";
    public const string VoidObligation = "VoidObligation";
    public const string HoldForManualDecision = "HoldForManualDecision";
}
