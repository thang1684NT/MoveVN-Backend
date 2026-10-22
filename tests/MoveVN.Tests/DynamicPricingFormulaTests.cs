using FluentAssertions;
using MoveVN.Application.Modules.DynamicPricing.Services;

namespace MoveVN.Tests;

public class DynamicPricingFormulaTests
{
[Theory]
    [InlineData(0.00, -0.10)]
    [InlineData(0.20, -0.10)]
    [InlineData(0.21, -0.05)]
    [InlineData(0.40, -0.05)]
    [InlineData(0.41, 0.00)]
    [InlineData(0.60, 0.00)]
    [InlineData(0.61, 0.10)]
    [InlineData(0.80, 0.10)]
    [InlineData(0.81, 0.15)]
    [InlineData(1.00, 0.15)]
    public void Demand_adjustment_matches_v1_brackets(decimal rate, decimal expected)
        => DynamicPricingFormula.GetDemandAdjustment(rate).Should().Be(expected);

    [Theory]
    [InlineData(0, 0.00)]
    [InlineData(2, 0.00)]
    [InlineData(3, -0.03)]
    [InlineData(6, -0.03)]
    [InlineData(7, -0.07)]
    [InlineData(13, -0.07)]
    [InlineData(14, -0.10)]
    public void Idle_adjustment_matches_v1_brackets(int idleDays, decimal expected)
        => DynamicPricingFormula.GetIdleAdjustment(idleDays).Should().Be(expected);

    [Fact]
    public void Formula_adds_adjustments_and_clamps_to_owner_range()
    {
        // dateAdjustment=0.10, demandRate=0.85 -> demandAdj=0.15, idleDays=4 -> idleAdj=-0.03
        // total = 0.10 + 0.15 - 0.03 = 0.22
        // multiplier = clamp(1.22, 0.80, 1.30) = 1.22
        // dynamicPrice = 500_000 * 1.22 = 610_000
        // finalPrice = clamp(610_000, 400_000, 700_000) = 610_000
        var result = DynamicPricingFormula.Calculate(
            basePrice: 500_000m,
            minPrice: 400_000m,
            maxPrice: 700_000m,
            dateAdjustment: 0.10m,
            demandRate: 0.85m,
            idleDays: 4);

        result.DemandAdjustment.Should().Be(0.15m);
        result.IdleAdjustment.Should().Be(-0.03m);
        result.TotalAdjustment.Should().Be(0.22m);
        result.FinalMultiplier.Should().Be(1.22m);
        result.FinalDailyPrice.Should().Be(610_000m);
    }

    [Fact]
    public void Multiplier_is_clamped_before_price_bounds()
    {
        // dateAdjustment=1.00, demandRate=1.00 -> demandAdj=0.15, idleDays=0 -> idleAdj=0
        // total = 1.00 + 0.15 + 0 = 1.15
        // multiplier = clamp(2.15, 0.80, 1.30) = 1.30
        // dynamicPrice = 500_000 * 1.30 = 650_000
        // finalPrice = clamp(650_000, 450_000, 600_000) = 600_000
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
