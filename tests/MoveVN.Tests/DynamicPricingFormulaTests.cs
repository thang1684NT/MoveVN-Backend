using FluentAssertions;
using MoveVN.Application.Modules.DynamicPricing.Services;

namespace MoveVN.Tests;

public class DynamicPricingFormulaTests
{
    [Theory]
    [InlineData(0.00, -0.05)]
    [InlineData(0.20, -0.05)]
    [InlineData(0.21, -0.02)]
    [InlineData(0.40, -0.02)]
    [InlineData(0.41, 0.00)]
    [InlineData(0.60, 0.00)]
    [InlineData(0.61, 0.05)]
    [InlineData(0.80, 0.05)]
    [InlineData(0.81, 0.08)]
    [InlineData(1.00, 0.08)]
    public void Demand_adjustment_matches_v1_brackets(decimal rate, decimal expected)
        => DynamicPricingFormula.GetDemandAdjustment(rate).Should().Be(expected);

    [Theory]
    [InlineData(0, 0.00)]
    [InlineData(2, 0.00)]
    [InlineData(3, -0.01)]
    [InlineData(6, -0.01)]
    [InlineData(7, -0.03)]
    [InlineData(13, -0.03)]
    [InlineData(14, -0.05)]
    public void Idle_adjustment_matches_v1_brackets(int idleDays, decimal expected)
        => DynamicPricingFormula.GetIdleAdjustment(idleDays).Should().Be(expected);

    [Fact]
    public void Formula_adds_adjustments_and_clamps_to_owner_range()
    {
        var result = DynamicPricingFormula.Calculate(
            basePrice: 500_000m,
            minPrice: 400_000m,
            maxPrice: 700_000m,
            dateAdjustment: 0.10m,
            demandRate: 0.85m,
            idleDays: 4);

        result.TotalAdjustment.Should().Be(0.17m);
        result.FinalMultiplier.Should().Be(1.17m);
        result.FinalDailyPrice.Should().Be(585_000m);
    }

    [Fact]
    public void Multiplier_is_clamped_before_price_bounds()
    {
        var result = DynamicPricingFormula.Calculate(
            basePrice: 500_000m,
            minPrice: 450_000m,
            maxPrice: 600_000m,
            dateAdjustment: 1.00m,
            demandRate: 1.00m,
            idleDays: 0);

        result.FinalMultiplier.Should().Be(1.30m);
        result.FinalDailyPrice.Should().Be(600_000m);
    }
}
