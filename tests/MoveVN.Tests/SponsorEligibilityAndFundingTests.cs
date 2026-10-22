using MoveVN.Application.Common.Exceptions;
using MoveVN.Application.Modules.Payments.Services;
using MoveVN.Application.Modules.Promotions.Services;
using MoveVN.Domain.Enums;

namespace MoveVN.Tests;

public class SponsorEligibilityAndFundingTests
{
    private static readonly DateTime CompletedAt = new(2026, 10, 1, 0, 0, 0, DateTimeKind.Utc);

    [Fact]
    public void Eligibility_NotCompleted_IsNotEligible()
    {
        var result = SponsorEligibilityChecker.Evaluate(new SponsorEligibilityInput(
            "DepositPaid", CompletedAt, CompletedAt.AddDays(3), TimeSpan.FromHours(48),
            false, 200_000m, 200_000m));

        Assert.False(result.IsEligible);
        Assert.Equal(0m, result.EligibleAmount);
    }

    [Fact]
    public void Eligibility_OpenDispute_Holds()
    {
        var result = SponsorEligibilityChecker.Evaluate(new SponsorEligibilityInput(
            "Completed", CompletedAt, CompletedAt.AddDays(3), TimeSpan.FromHours(48),
            true, 200_000m, 200_000m));

        Assert.False(result.IsEligible);
        Assert.Equal(SponsorObligationStatus.OnHold, result.Status);
    }

    [Fact]
    public void Eligibility_BeforeWaitingPeriod_IsNotEligible()
    {
        var result = SponsorEligibilityChecker.Evaluate(new SponsorEligibilityInput(
            "Completed", CompletedAt, CompletedAt.AddHours(47), TimeSpan.FromHours(48),
            false, 200_000m, 200_000m));

        Assert.False(result.IsEligible);
    }

    [Fact]
    public void Eligibility_Matured_CapsAtEarmarkedCollection()
    {
        // Partial collection: earmarked 60k of a 200k obligation.
        var result = SponsorEligibilityChecker.Evaluate(new SponsorEligibilityInput(
            "Completed", CompletedAt, CompletedAt.AddDays(3), TimeSpan.FromHours(48),
            false, 200_000m, 60_000m));

        Assert.True(result.IsEligible);
        Assert.Equal(60_000m, result.EligibleAmount);
    }

    [Fact]
    public void Eligibility_ZeroObligation_IsNotEligible()
    {
        var result = SponsorEligibilityChecker.Evaluate(new SponsorEligibilityInput(
            "Completed", CompletedAt, CompletedAt.AddDays(3), TimeSpan.FromHours(48),
            false, 0m, 200_000m));

        Assert.False(result.IsEligible);
    }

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

    [Fact]
    public void Cancellation_NoObligation_NoAction()
    {
        Assert.Equal(SponsorCancellationOutcome.NoAction,
            SponsorCancellationClassifier.Classify(null, 0m, false));
    }

    [Fact]
    public void Cancellation_UnpaidObligation_Voids()
    {
        Assert.Equal(SponsorCancellationOutcome.VoidObligation,
            SponsorCancellationClassifier.Classify(SponsorObligationStatus.Eligible, 0m, false));
    }

    [Fact]
    public void Cancellation_PaidObligation_HoldsForManualDecision()
    {
        Assert.Equal(SponsorCancellationOutcome.HoldForManualDecision,
            SponsorCancellationClassifier.Classify(SponsorObligationStatus.Paid, 200_000m, false));
    }

    [Fact]
    public void Cancellation_OpenDispute_AlwaysHolds()
    {
        Assert.Equal(SponsorCancellationOutcome.HoldForManualDecision,
            SponsorCancellationClassifier.Classify(SponsorObligationStatus.Pending, 0m, true));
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
