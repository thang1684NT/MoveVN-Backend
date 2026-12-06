using FluentAssertions;
using MoveVN.Application.Modules.Bookings.Services;
using MoveVN.Domain.Entities;

namespace MoveVN.Tests;

public class DefaultLateReturnPolicyTests
{
    private static Booking Booking() => new()
    {
        Id = 42, VehicleId = 31, TotalDays = 3, BasePrice = 2_400_000m,
        PlatformFee = 120_000m, DeliveryFee = 200_000m, PromotionDiscount = 300_000m,
        EndDate = new DateTime(2026, 12, 1, 10, 0, 0, DateTimeKind.Utc)
    };

    [Theory]
    [InlineData(0, 0)]
    [InlineData(1, 0)]
    [InlineData(1.5, 40000)]
    [InlineData(3, 160000)]
    [InlineData(6, 400000)]
    [InlineData(6.01, 800000)]
    [InlineData(7, 800000)]
    [InlineData(24, 800000)]
    [InlineData(25, 1600000)]
    [InlineData(240, 8000000)]
    public void Default_ChargesApprovedAmounts(double lateHours, decimal expected)
    {
        var booking = Booking();
        var term = BookingSurchargeTerms.Snapshot(booking, []).Single();
        term.PolicySource.Should().Be("System");
        term.VehicleSurchargePolicyId.Should().BeNull();
        term.UnitPrice.Should().Be(80_000m);
        term.LateDailyRate.Should().Be(800_000m);
        term.MaxAmount.Should().BeNull();
        (LateReturnSurchargeCalculator.Calculate(booking, booking.EndDate.AddHours(lateHours), term)?.Amount ?? 0m)
            .Should().Be(expected);
    }

    [Fact]
    public void OwnerPolicy_IncludingExplicitFreePolicy_TakesPrecedenceAndStaysFrozen()
    {
        var booking = Booking();
        var policy = new VehicleSurchargePolicy { Id = 7, FeeType = "lateRETURN", CalculationMethod = "PerHour",
            UnitPrice = 0m, LateGraceHours = 2, LateDayThresholdHours = 8, MaxAmount = 100_000m };
        var term = BookingSurchargeTerms.Snapshot(booking, [policy]).Single();
        policy.UnitPrice = 500_000m;
        term.PolicySource.Should().Be("Owner");
        term.VehicleSurchargePolicyId.Should().Be(7);
        term.UnitPrice.Should().Be(0);
        term.LateGraceHours.Should().Be(2);
        term.LateDayThresholdHours.Should().Be(8);
        term.MaxAmount.Should().Be(100_000m);
        LateReturnSurchargeCalculator.Calculate(booking, booking.EndDate.AddHours(3), term).Should().BeNull();
    }

    [Fact]
    public void OtherFeesArePreserved_AndInactiveLatePolicyDoesNotDisableDefault()
    {
        var terms = BookingSurchargeTerms.Snapshot(Booking(), [
            new VehicleSurchargePolicy { Id = 1, FeeType = "Cleaning", UnitPrice = 200_000m },
            new VehicleSurchargePolicy { Id = 2, FeeType = "LateReturn", IsActive = false }
        ]);
        terms.Should().HaveCount(2);
        terms.Single(t => t.FeeType == "Cleaning").UnitPrice.Should().Be(200_000m);
        terms.Single(t => t.FeeType == "LateReturn").PolicySource.Should().Be("System");
    }

    [Fact]
    public void DefaultUsesAgreedAverageRentalPrice_AndDoesNotChangeWhenBookingChanges()
    {
        var booking = Booking();
        booking.BasePrice = 2_000_000m;
        var term = BookingSurchargeTerms.Snapshot(booking, []).Single();
        booking.BasePrice = 9_000_000m;
        term.LateDailyRate.Should().Be(666_667m);
        term.UnitPrice.Should().Be(66_667m);
        term.Description.Should().Contain("666.667 VNĐ").And.Contain("10%");
    }
}
