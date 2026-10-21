using MoveVN.Application.Modules.Bookings.Services;
using MoveVN.Application.Modules.Promotions.Services;

namespace MoveVN.Tests;

// ANALYSIS-SAFE TESTS ONLY — pure arithmetic documenting the approved D1-A
// full-collection illustrations (P=1_000_000, V=200_000, F=100_000).
// These tests duplicate the allocation formulas (no shared calculator exists yet)
// and change no production behavior. They must NOT be read as authorization to
// pay sponsorship against a partial deposit (see DepositOnly test).
// D4 note: 0%/100% cases below verify ARITHMETIC only; whether 0%/100% are
// permitted policy remains an unresolved PO decision.
public class VoucherSponsorshipAllocationTests
{
    private const decimal P = 1_000_000m;
    private const decimal V = 200_000m;
    private const decimal F = 100_000m;
    private const decimal C = P - V; // 800_000 customer payable (full collection)

    [Fact]
    public void Owner_FullCollection_Balances()
    {
        const decimal ownerShare = V; // s = 0
        const decimal systemShare = 0m;
        var ownerEntitlement = P - F - ownerShare; // 700_000

        var settlement = EscrowSettlementCalculator.ForCompletion(C, F);

        Assert.Equal(800_000m, C);
        Assert.Equal(700_000m, ownerEntitlement);
        Assert.Equal(700_000m, settlement.OwnerAmount);
        Assert.Equal(100_000m, settlement.PlatformFee);
        // Invariant: CustomerCashReceived + SponsorCompensation = OwnerPayout + PlatformFeeRevenue
        Assert.Equal(C + systemShare, settlement.OwnerAmount + settlement.PlatformFee);
        // PlatformNet = PlatformFeeRevenue - SponsorExpense
        Assert.Equal(100_000m, settlement.PlatformFee - systemShare);
    }

    [Fact]
    public void System_FullCollection_Balances_WithCompensation()
    {
        const decimal ownerShare = 0m; // s = 1
        const decimal systemShare = V;
        var ownerEntitlement = P - F - ownerShare; // 900_000 target
        const decimal compensation = V; // SponsorCompensation = SystemVoucherShare (full collection)

        var settlement = EscrowSettlementCalculator.ForCompletion(C, F);

        Assert.Equal(900_000m, ownerEntitlement);
        Assert.Equal(700_000m, settlement.OwnerAmount); // escrow alone is NOT enough
        Assert.Equal(compensation, ownerEntitlement - settlement.OwnerAmount);
        Assert.Equal(C + compensation, settlement.OwnerAmount + compensation + settlement.PlatformFee);
        Assert.Equal(-100_000m, settlement.PlatformFee - systemShare);
    }

    [Fact]
    public void Shared5050_FullCollection_Balances_WithCompensation()
    {
        var (ownerShare, systemShare) = SplitShared(V, 50m);
        var ownerEntitlement = P - F - ownerShare; // 800_000 target
        var compensation = systemShare;

        var settlement = EscrowSettlementCalculator.ForCompletion(C, F);

        Assert.Equal(100_000m, ownerShare);
        Assert.Equal(100_000m, systemShare);
        Assert.Equal(800_000m, ownerEntitlement);
        Assert.Equal(compensation, ownerEntitlement - settlement.OwnerAmount);
        Assert.Equal(0m, settlement.PlatformFee - systemShare);
    }

    [Theory]
    [InlineData(200_000, 50, 100_000, 100_000)]
    [InlineData(100_001, 50, 50_000, 50_001)] // midpoint rounds per Math.Round(x, 0) default; remainder to SYSTEM
    [InlineData(200_000, 33.33, 66_660, 133_340)]
    [InlineData(99_999, 30, 30_000, 69_999)]
    [InlineData(100_000, 0, 0, 100_000)] // arithmetic only; 0% permissibility unresolved (D4)
    [InlineData(100_000, 100, 100_000, 0)] // arithmetic only; 100% permissibility unresolved (D4)
    public void Shared_Rounding_SplitAlwaysSumsToVoucher(decimal voucher, decimal ownerPercent, decimal expectedOwner, decimal expectedSystem)
    {
        var (ownerShare, systemShare) = SplitShared(voucher, ownerPercent);

        Assert.Equal(expectedOwner, ownerShare);
        Assert.Equal(expectedSystem, systemShare);
        Assert.Equal(voucher, ownerShare + systemShare);
    }

    [Fact]
    public void DepositOnly_DoesNotImplyFullCollection()
    {
        // 30% deposit on the post-voucher total: escrow reflects ACTUAL collection only.
        var escrow = Math.Round(C * 30m / 100m, 0); // 240_000
        var settlement = EscrowSettlementCalculator.ForCompletion(escrow, F);

        Assert.Equal(240_000m, escrow);
        Assert.Equal(140_000m, settlement.OwnerAmount);
        Assert.Equal(100_000m, settlement.PlatformFee);
        // Escrow-derived owner amount must NOT be mistaken for the full-collection entitlement.
        Assert.NotEqual(700_000m, settlement.OwnerAmount); // cf. Owner full-collection 700_000
        Assert.Equal(escrow, settlement.OwnerAmount + settlement.PlatformFee);
    }

    // Delegates to the production calculator (single source of truth); the
    // System share remains an annotation, not evidence of payment.
    private static (decimal OwnerShare, decimal SystemShare) SplitShared(decimal voucher, decimal ownerPercent)
        => VoucherSponsorshipCalculator.Split(voucher, "Shared", ownerPercent);
}
