using FluentAssertions;
using MoveVN.Application.Modules.Bookings.Services;
using Xunit;

namespace MoveVN.Tests;

public class DeliveryPricingTests
{
    [Fact]
    public void HaversineKm_HanoiToHcmc_IsAbout1145Km()
    {
        var km = DeliveryPricing.HaversineKm(21.0278, 105.8342, 10.8231, 106.6297);

        km.Should().BeInRange(1100, 1200);
    }

    [Fact]
    public void HaversineKm_SamePoint_IsZero()
    {
        DeliveryPricing.HaversineKm(10.762622, 106.660172, 10.762622, 106.660172)
            .Should().BeApproximately(0, precision: 6);
    }

    [Fact]
    public void Calculate_WithinFreeRadius_IsFree()
    {
        var quote = DeliveryPricing.Calculate(3.2, freeRadiusKm: 5m, feePerKm: 10000m, maxRadiusKm: 50m);

        quote.ExceedsMax.Should().BeFalse();
        quote.DistanceKm.Should().Be(3.2m);
        quote.Fee.Should().Be(0m);
    }

    [Fact]
    public void Calculate_ExactlyFreeRadius_IsFree()
    {
        var quote = DeliveryPricing.Calculate(5.0, freeRadiusKm: 5m, feePerKm: 10000m, maxRadiusKm: 50m);

        quote.ExceedsMax.Should().BeFalse();
        quote.Fee.Should().Be(0m);
    }

    [Fact]
    public void Calculate_BeyondFreeRadius_ChargesPerKm()
    {
        var quote = DeliveryPricing.Calculate(12.5, freeRadiusKm: 5m, feePerKm: 10000m, maxRadiusKm: 50m);

        quote.ExceedsMax.Should().BeFalse();
        quote.DistanceKm.Should().Be(12.5m);
        quote.Fee.Should().Be(75000m);
    }

    [Fact]
    public void Calculate_RoundsDistanceToOneDecimal_BeforeFee()
    {
        var quote = DeliveryPricing.Calculate(12.55, freeRadiusKm: 5m, feePerKm: 10000m, maxRadiusKm: 50m);

        quote.DistanceKm.Should().Be(12.6m);
        quote.Fee.Should().Be(76000m);
    }

    [Fact]
    public void Calculate_ExactlyMaxRadius_IsAllowed()
    {
        var quote = DeliveryPricing.Calculate(50.0, freeRadiusKm: 5m, feePerKm: 10000m, maxRadiusKm: 50m);

        quote.ExceedsMax.Should().BeFalse();
        quote.Fee.Should().Be(450000m);
    }

    [Fact]
    public void Calculate_BeyondMaxRadius_ExceedsMax()
    {
        var quote = DeliveryPricing.Calculate(50.06, freeRadiusKm: 5m, feePerKm: 10000m, maxRadiusKm: 50m);

        quote.ExceedsMax.Should().BeTrue();
        quote.DistanceKm.Should().Be(50.1m);
        quote.Fee.Should().Be(0m);
    }

    [Fact]
    public void EffectivePolicy_VehicleValuesWin()
    {
        var policy = DeliveryPricing.EffectivePolicy(10m, 20000m, 100m, 5m, 10000m, 50m);

        policy.Should().Be((10m, 20000m, 100m));
    }

    [Fact]
    public void EffectivePolicy_MissingValuesFallBackToPlatform()
    {
        var policy = DeliveryPricing.EffectivePolicy(null, 20000m, null, 5m, 10000m, 50m);

        policy.Should().Be((5m, 20000m, 50m));
    }
}
