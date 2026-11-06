using MoveVN.Application.Common.Exceptions;
using MoveVN.Application.Modules.Payments.Services;
using MoveVN.Application.Modules.Promotions.Services;

namespace MoveVN.Tests;

public class SponsorEligibilityAndFundingTests
{
    [Fact]
    public void Funding_SufficientBalance_ProceedsFullAmount()
    {
        var decision = SponsorFundingGate.Evaluate(200_000m, 500_000m, "sponsor_1");

        Assert.Equal(SponsorFundingOutcome.Proceed, decision.Outcome);
        Assert.Equal(200_000m, decision.Amount);
        Assert.Equal(0m, decision.Shortfall);
    }

    [Fact]
    public void Funding_InsufficientBalance_HoldsWithoutPartialPay()
    {
        var decision = SponsorFundingGate.Evaluate(200_000m, 50_000m, "sponsor_1");

        Assert.Equal(SponsorFundingOutcome.HoldPending, decision.Outcome);
        Assert.Equal(0m, decision.Amount);
        Assert.Equal(150_000m, decision.Shortfall);
    }

    [Fact]
    public void Funding_NothingDue()
    {
        var decision = SponsorFundingGate.Evaluate(0m, 0m, "sponsor_1");

        Assert.Equal(SponsorFundingOutcome.NothingDue, decision.Outcome);
    }

    [Fact]
    public void Funding_NegativeAmount_IsRejected()
    {
        Assert.Throws<ValidationException>(() => SponsorFundingGate.Evaluate(-1m, 500_000m, "sponsor_1"));
    }

}

public class RemainingBalanceCalculatorTests
{
    [Fact]
    public void Outstanding_PartialCollection()
    {
        // Total 800k, collected deposit 240k, no refund -> 560k outstanding.
        Assert.Equal(560_000m, RemainingBalanceCalculator.ComputeOutstanding(800_000m, 240_000m, 0m));
    }

    [Fact]
    public void Outstanding_AccountsForRefund()
    {
        Assert.Equal(700_000m, RemainingBalanceCalculator.ComputeOutstanding(800_000m, 240_000m, 140_000m));
    }

    [Fact]
    public void Outstanding_FullyCollected_IsZero()
    {
        Assert.Equal(0m, RemainingBalanceCalculator.ComputeOutstanding(800_000m, 800_000m, 0m));
    }

    [Fact]
    public void Outstanding_RefundAboveCollected_IsRejected()
    {
        Assert.Throws<ValidationException>(() => RemainingBalanceCalculator.ComputeOutstanding(800_000m, 100_000m, 150_000m));
    }

    [Fact]
    public void ValidatePayment_Overpayment_IsRejected()
    {
        RemainingBalanceCalculator.ValidatePaymentAmount(560_000m, 560_000m);
        Assert.Throws<ValidationException>(() => RemainingBalanceCalculator.ValidatePaymentAmount(560_001m, 560_000m));
        Assert.Throws<ValidationException>(() => RemainingBalanceCalculator.ValidatePaymentAmount(0m, 560_000m));
    }
}
