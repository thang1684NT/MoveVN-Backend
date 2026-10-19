namespace MoveVN.Application.Modules.Promotions.Services;

/// <summary>
/// Allocation of one completed booking's escrow between the platform fee, the
/// owner, and the platform-sponsored voucher subsidy (D2-A / D3-A).
/// Pure arithmetic on whole VND — no wallet I/O, no state mutation.
///
/// Definitions (all &gt;= 0):
///   FeeCollected      = min(FeeDue, Escrow)         — fee actually covered by held escrow
///   FeeReceivable     = FeeDue - FeeCollected       — shortfall the OWNER must pay
///   SponsorSubsidy    = platform share of the voucher (SYSTEM=100%, SHARED=50%, OWNER=0)
///   OwnerEscrowCredit = Escrow - FeeCollected       — owner's slice of the held escrow
///   OwnerPayout       = OwnerEscrowCredit + SponsorSubsidy
///   PlatformNet       = FeeCollected - SponsorSubsidy   (negative => platform spends its budget)
/// </summary>
public sealed record SponsorSettlement(
    decimal PlatformFeeDue,
    decimal PlatformFeeCollected,
    decimal FeeReceivable,
    decimal SponsorSubsidy,
    decimal OwnerEscrowCredit,
    decimal OwnerPayout,
    decimal PlatformNet);

public static class SponsorSettlementCalculator
{
    public static SponsorSettlement Compute(
        decimal escrowCollected,
        decimal platformFeeDue,
        decimal sponsorSubsidy)
    {
        var escrow = Math.Max(escrowCollected, 0m);
        var feeDue = Math.Max(platformFeeDue, 0m);
        var subsidy = Math.Max(sponsorSubsidy, 0m);

        var feeCollected = Math.Min(feeDue, escrow);
        var feeReceivable = feeDue - feeCollected;
        var ownerEscrowCredit = escrow - feeCollected;
        var ownerPayout = ownerEscrowCredit + subsidy;
        var platformNet = feeCollected - subsidy;

        return new SponsorSettlement(
            feeDue, feeCollected, feeReceivable, subsidy,
            ownerEscrowCredit, ownerPayout, platformNet);
    }
}
