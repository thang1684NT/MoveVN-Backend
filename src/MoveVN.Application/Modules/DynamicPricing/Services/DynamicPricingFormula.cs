using MoveVN.Application.Modules.DynamicPricing.DTOs;

namespace MoveVN.Application.Modules.DynamicPricing.Services;

public static class DynamicPricingFormula
{
    public static decimal GetDemandAdjustment(decimal demandRate)
    {
        var rate = Math.Clamp(demandRate, 0m, 1m);
        if (rate <= 0.20m) return -0.05m;
        if (rate <= 0.40m) return -0.02m;
        if (rate <= 0.60m) return 0m;
        if (rate <= 0.80m) return 0.05m;
        return 0.08m;
    }

    public static decimal GetIdleAdjustment(int idleDays)
    {
        if (idleDays <= 2) return 0m;
        if (idleDays <= 6) return -0.01m;
        if (idleDays <= 13) return -0.03m;
        return -0.05m;
    }

    public static DynamicPricingFormulaResult Calculate(
        decimal basePrice,
        decimal minPrice,
        decimal maxPrice,
        decimal dateAdjustment,
        decimal demandRate,
        int idleDays)
    {
        if (basePrice <= 0m || minPrice <= 0m || maxPrice <= 0m || minPrice > maxPrice)
            throw new ArgumentOutOfRangeException(nameof(basePrice), "Pricing inputs must be positive and minPrice must not exceed maxPrice.");

        var demandAdjustment = GetDemandAdjustment(demandRate);
        var idleAdjustment = GetIdleAdjustment(idleDays);
        var totalAdjustment = dateAdjustment + demandAdjustment + idleAdjustment;
        var multiplier = Math.Clamp(1m + totalAdjustment, 0.80m, 1.30m);
        var dynamicPrice = basePrice * multiplier;
        var finalPrice = Math.Clamp(dynamicPrice, minPrice, maxPrice);

        return new DynamicPricingFormulaResult(
            demandAdjustment,
            idleAdjustment,
            totalAdjustment,
            multiplier,
            Math.Round(finalPrice, 0, MidpointRounding.AwayFromZero));
    }
}
