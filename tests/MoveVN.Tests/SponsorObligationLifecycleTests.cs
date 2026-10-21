using MoveVN.Application.Common.Exceptions;
using MoveVN.Application.Modules.Promotions.Services;
using MoveVN.Domain.Enums;

namespace MoveVN.Tests;

public class SponsorObligationLifecycleTests
{
    private const string Key = "sponsor_obligation_1";

    [Fact]
    public void Create_ComputesOwnerShare_AndStartsPending()
    {
        var ob = SponsorObligationLifecycle.CreateObligation(10, 20, "Shared", 200_000m, 100_000m, Key);

        Assert.Equal(10L, ob.BookingId);
        Assert.Equal(100_000m, ob.OwnerShare);
        Assert.Equal(100_000m, ob.ObligatedAmount);
        Assert.Equal(SponsorObligationStatus.Pending, ob.Status);
        Assert.Equal(0m, ob.PaidAmount);
    }

    [Theory]
    [InlineData(0)]
    [InlineData(-1)]
    public void Create_RejectsNonPositiveBookingId(long bookingId)
    {
        Assert.Throws<ValidationException>(() =>
            SponsorObligationLifecycle.CreateObligation(bookingId, 20, "System", 200_000m, 200_000m, Key));
    }

    [Fact]
    public void Create_RejectsUnknownSponsorType()
    {
        Assert.Throws<ValidationException>(() =>
            SponsorObligationLifecycle.CreateObligation(10, 20, "Unknown", 200_000m, 0m, Key));
    }

    [Fact]
    public void Create_RejectsShareAboveDiscount()
    {
        Assert.Throws<ValidationException>(() =>
            SponsorObligationLifecycle.CreateObligation(10, 20, "System", 200_000m, 200_001m, Key));
    }

    [Fact]
    public void Create_RejectsEmptyIdempotencyKey()
    {
        Assert.Throws<ValidationException>(() =>
            SponsorObligationLifecycle.CreateObligation(10, 20, "System", 200_000m, 200_000m, "  "));
    }

    [Fact]
    public void FullLifecycle_Pending_Eligible_Paid()
    {
        var ob = SponsorObligationLifecycle.CreateObligation(10, 20, "System", 200_000m, 200_000m, Key);

        SponsorObligationLifecycle.GrantEligibility(ob, 200_000m);
        Assert.Equal(SponsorObligationStatus.Eligible, ob.Status);

        SponsorObligationLifecycle.RecordPayment(ob, 200_000m);
        Assert.Equal(SponsorObligationStatus.Paid, ob.Status);
        Assert.Equal(200_000m, ob.PaidAmount);
    }

    [Fact]
    public void RecordPayment_AboveEligible_IsRejected()
    {
        var ob = SponsorObligationLifecycle.CreateObligation(10, 20, "System", 200_000m, 200_000m, Key);
        SponsorObligationLifecycle.GrantEligibility(ob, 150_000m);

        Assert.Throws<ValidationException>(() => SponsorObligationLifecycle.RecordPayment(ob, 150_001m));
        Assert.Equal(SponsorObligationStatus.Eligible, ob.Status);
        Assert.Equal(0m, ob.PaidAmount);
    }

    [Fact]
    public void RecordPayment_TwiceAboveTotal_IsRejected_NoDoublePay()
    {
        var ob = SponsorObligationLifecycle.CreateObligation(10, 20, "System", 200_000m, 200_000m, Key);
        SponsorObligationLifecycle.GrantEligibility(ob, 200_000m);
        SponsorObligationLifecycle.RecordPayment(ob, 200_000m);

        Assert.Throws<ValidationException>(() => SponsorObligationLifecycle.RecordPayment(ob, 1m));
        Assert.Equal(200_000m, ob.PaidAmount);
    }

    [Fact]
    public void GrantEligibility_AboveObligated_IsRejected()
    {
        var ob = SponsorObligationLifecycle.CreateObligation(10, 20, "Shared", 200_000m, 100_000m, Key);

        Assert.Throws<ValidationException>(() => SponsorObligationLifecycle.GrantEligibility(ob, 100_001m));
        Assert.Equal(SponsorObligationStatus.Pending, ob.Status);
    }

    [Fact]
    public void Cancel_VoidsUnpaidPortion()
    {
        var ob = SponsorObligationLifecycle.CreateObligation(10, 20, "System", 200_000m, 200_000m, Key);
        SponsorObligationLifecycle.GrantEligibility(ob, 200_000m);

        SponsorObligationLifecycle.Cancel(ob, "booking cancelled");

        Assert.Equal(SponsorObligationStatus.Cancelled, ob.Status);
        Assert.Equal(200_000m, ob.CancelledAmount);
    }

    [Fact]
    public void Cancel_Paid_IsRejected_UseRecoveryFlag()
    {
        var ob = SponsorObligationLifecycle.CreateObligation(10, 20, "System", 200_000m, 200_000m, Key);
        SponsorObligationLifecycle.GrantEligibility(ob, 200_000m);
        SponsorObligationLifecycle.RecordPayment(ob, 200_000m);

        Assert.Throws<ValidationException>(() => SponsorObligationLifecycle.Cancel(ob, "too late"));
        SponsorObligationLifecycle.FlagForRecovery(ob, "manual review");
        Assert.Equal(SponsorObligationStatus.RecoveryPending, ob.Status);
    }

    [Fact]
    public void Hold_Resume_Roundtrip()
    {
        var ob = SponsorObligationLifecycle.CreateObligation(10, 20, "System", 200_000m, 200_000m, Key);

        SponsorObligationLifecycle.Hold(ob, "dispute opened");
        Assert.Equal(SponsorObligationStatus.OnHold, ob.Status);

        SponsorObligationLifecycle.Resume(ob, SponsorObligationStatus.Pending);
        Assert.Equal(SponsorObligationStatus.Pending, ob.Status);

        Assert.Throws<ValidationException>(() => SponsorObligationLifecycle.Resume(ob, SponsorObligationStatus.Paid));
    }

    [Fact]
    public void TerminalStates_RejectFurtherTransitions()
    {
        var ob = SponsorObligationLifecycle.CreateObligation(10, 20, "System", 200_000m, 200_000m, Key);
        SponsorObligationLifecycle.Cancel(ob, "cancelled");

        Assert.Throws<ValidationException>(() => SponsorObligationLifecycle.GrantEligibility(ob, 1m));
        Assert.Throws<ValidationException>(() => SponsorObligationLifecycle.Hold(ob, "x"));
    }
}
