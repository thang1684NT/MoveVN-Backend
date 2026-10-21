namespace MoveVN.Domain.Enums;

// Lifecycle of a sponsor obligation. Terminal states: Paid, Cancelled.
// RecoveryPending is a manual-review flag for post-payment issues; it has no
// automatic exit — resolution happens outside the state machine.
public static class SponsorObligationStatus
{
    public const string Pending = "Pending";
    public const string Eligible = "Eligible";
    public const string Paid = "Paid";
    public const string Cancelled = "Cancelled";
    public const string OnHold = "OnHold";
    public const string RecoveryPending = "RecoveryPending";
}
