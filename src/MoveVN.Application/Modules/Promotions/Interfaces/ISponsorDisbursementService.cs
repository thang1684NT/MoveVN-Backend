namespace MoveVN.Application.Modules.Promotions.Interfaces;

public enum SponsorDisbursementOutcome
{
    NothingDue,
    Disbursed,
    AlreadyDisbursed,
    InsufficientFunds,
    NoObligation,
    NotPayable,
}

public sealed record SponsorDisbursementResult(
    SponsorDisbursementOutcome Outcome,
    decimal Amount,
    decimal Shortfall,
    string Message);

/// <summary>
/// Moves the platform-sponsored share of a voucher from the platform wallet to
/// the owner's wallet (D2-A). Never creates balance, never overpays the
/// obligation, and is idempotent per booking. An obligation is only marked Paid
/// after the ledger transfer actually commits.
/// </summary>
public interface ISponsorDisbursementService
{
    Task<SponsorDisbursementResult> DisburseAsync(
        long bookingId,
        long ownerId,
        decimal sponsorAmount,
        DateTime occurredAt,
        CancellationToken ct = default);
}
