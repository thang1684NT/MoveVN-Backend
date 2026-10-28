namespace MoveVN.Application.Modules.Promotions.Services;

/// <summary>
/// Single source of truth for the customer-facing voucher discount.
/// Booking creation and the preview/validate endpoint MUST both use this so the
/// number shown before checkout is the number charged at checkout.
///
/// Only the arithmetic lives here: eligibility (dates, vehicle type, owner,
/// approval, sponsor gate, quotas) stays in the calling services.
/// </summary>
public static class PromotionDiscountCalculator
{
    /// <summary>Long-rental tiers, identical to the historical booking behaviour.</summary>
    private static readonly (int MinDays, int MaxDays, decimal DiscountPercent)[] RentalDiscountTiers =
    {
        (3, 4, 5m),
        (5, 6, 10m),
        (7, 29, 15m),
        (30, int.MaxValue, 25m),
    };

    public static decimal RentalDiscountPercent(int totalDays)
    {
        foreach (var tier in RentalDiscountTiers.OrderByDescending(t => t.MinDays))
        {
            if (totalDays >= tier.MinDays && totalDays <= tier.MaxDays)
                return tier.DiscountPercent;
        }
        return 0m;
    }

    /// <summary>Rental price after the long-rental tier discount (before vouchers/delivery).</summary>
    public static decimal ApplyRentalTierDiscount(decimal basePrice, int totalDays)
    {
        if (basePrice <= 0m) return 0m;
        var percent = RentalDiscountPercent(totalDays);
        return basePrice - Math.Round(basePrice * percent / 100m, 0);
    }

    /// <summary>
    /// Voucher value for an order: fixed or percentage, capped by MaxDiscountAmount
    /// and never larger than the order itself. Returns whole VND.
    /// </summary>
    public static decimal Calculate(decimal orderAmount, string discountType, decimal discountValue, decimal? maxDiscountAmount)
    {
        if (orderAmount <= 0m) return 0m;

        var discount = string.Equals(discountType, "Fixed", StringComparison.OrdinalIgnoreCase)
            ? discountValue
            : Math.Round(orderAmount * discountValue / 100m, 0);

        if (maxDiscountAmount.HasValue && discount > maxDiscountAmount.Value)
            discount = maxDiscountAmount.Value;

        return Math.Clamp(discount, 0m, orderAmount);
    }
}
