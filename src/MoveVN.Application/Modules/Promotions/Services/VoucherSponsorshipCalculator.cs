namespace MoveVN.Application.Modules.Promotions.Services;

/// <summary>
/// Single source of truth for voucher sponsorship ALLOCATION (D1-A, D4).
/// Pure function — records how a discount is ATTRIBUTED between owner and
/// MoveVN. It never moves money: <see cref="Split"/> output (notably the
/// System share) is an annotation for <c>PromotionUsage</c>, NOT evidence
/// that a sponsor transfer occurred. Actual sponsor payment requires a
/// successful, traceable ledger transaction, which does not exist yet.
/// Rounding: owner share is rounded to whole VND, remainder goes to System
/// so that OwnerShare + SystemShare always equals the discount.
/// The 50% default preserves long-standing behavior; whether 0%/100% ratios
/// are permitted policy remains an unresolved PO decision (D4).
/// </summary>
public static class VoucherSponsorshipCalculator
{
    public const decimal DefaultOwnerBearsPercent = 50m;

    public static (decimal OwnerShare, decimal SystemShare) Split(
        decimal discountAmount,
        string whoBears,
        decimal? ownerBearsPercent)
    {
        switch (whoBears)
        {
            case "System":
                return (0m, discountAmount);
            case "Owner":
                return (discountAmount, 0m);
            case "Shared":
                var ownerPct = ownerBearsPercent ?? DefaultOwnerBearsPercent;
                var ownerShare = Math.Round(discountAmount * ownerPct / 100m, 0);
                return (ownerShare, discountAmount - ownerShare);
            default:
                return (0m, 0m);
        }
    }
}
