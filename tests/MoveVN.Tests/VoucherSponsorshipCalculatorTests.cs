using MoveVN.Application.Modules.Promotions.Services;

namespace MoveVN.Tests;

// Pure unit tests for the shared allocation calculator.
// Allocation only: SystemShare output is an annotation, never a payment.
// 0%/100% cases verify arithmetic; policy permissibility is unresolved (D4).
public class VoucherSponsorshipCalculatorTests
{
    [Fact]
    public void Owner_BearsFullDiscount()
    {
        var (owner, system) = VoucherSponsorshipCalculator.Split(200_000m, "Owner", null);

        Assert.Equal(200_000m, owner);
        Assert.Equal(0m, system);
    }

    [Fact]
    public void System_BearsFullDiscount()
    {
        var (owner, system) = VoucherSponsorshipCalculator.Split(200_000m, "System", null);

        Assert.Equal(0m, owner);
        Assert.Equal(200_000m, system);
    }

    [Fact]
    public void Shared_NullPercent_DefaultsToFifty()
    {
        var (owner, system) = VoucherSponsorshipCalculator.Split(200_000m, "Shared", null);

        Assert.Equal(100_000m, owner);
        Assert.Equal(100_000m, system);
    }

    [Theory]
    [InlineData(200_000, 50, 100_000, 100_000)]
    [InlineData(100_001, 50, 50_000, 50_001)]
    [InlineData(200_000, 33.33, 66_660, 133_340)]
    [InlineData(99_999, 30, 30_000, 69_999)]
    [InlineData(100_000, 0, 0, 100_000)]
    [InlineData(100_000, 100, 100_000, 0)]
    public void Shared_Rounding_RemainderGoesToSystem_AndSumsToDiscount(
        decimal discount, decimal percent, decimal expectedOwner, decimal expectedSystem)
    {
        var (owner, system) = VoucherSponsorshipCalculator.Split(discount, "Shared", percent);

        Assert.Equal(expectedOwner, owner);
        Assert.Equal(expectedSystem, system);
        Assert.Equal(discount, owner + system);
    }

    [Theory]
    [InlineData("Unknown")]
    [InlineData("")]
    public void UnknownWhoBears_AllocatesNothing(string whoBears)
    {
        var (owner, system) = VoucherSponsorshipCalculator.Split(200_000m, whoBears, null);

        Assert.Equal(0m, owner);
        Assert.Equal(0m, system);
    }
}
