namespace MoveVN.Application.Modules.DynamicPricing.DTOs;

public static class PricingRuleCategories
{
    public const string Holiday = "Holiday";
    public const string Tet = "Tet";
    public const string SpecialEvent = "SpecialEvent";

    public static readonly IReadOnlySet<string> All = new HashSet<string>(StringComparer.OrdinalIgnoreCase)
    {
        Holiday,
        Tet,
        SpecialEvent,
    };
}

public sealed class PricingQuoteRequest
{
    public DateTime StartDateTime { get; set; }
    public DateTime EndDateTime { get; set; }
}

public sealed class DailyPriceResponse
{
    public DateOnly RentalDate { get; set; }
    public decimal BasePrice { get; set; }
    public decimal DateAdjustment { get; set; }
    public decimal DemandRate { get; set; }
    public decimal DemandAdjustment { get; set; }
    public int IdleDays { get; set; }
    public decimal IdleAdjustment { get; set; }
    public decimal TotalAdjustment { get; set; }
    public decimal FinalMultiplier { get; set; }
    public decimal FinalDailyPrice { get; set; }
    public List<string> AppliedRuleNames { get; set; } = [];
}

public sealed class PricingQuoteResponse
{
    public string QuoteId { get; set; } = string.Empty;
    public long VehicleId { get; set; }
    public DateTime StartDateTime { get; set; }
    public DateTime EndDateTime { get; set; }
    public List<DailyPriceResponse> DailyPrices { get; set; } = [];
    public decimal TotalDynamicPrice { get; set; }
    public int RentalDays { get; set; }
    public decimal AverageDailyPrice { get; set; }
    public DateTime ExpiresAt { get; set; }
}

public readonly record struct DynamicPricingFormulaResult(
    decimal DemandAdjustment,
    decimal IdleAdjustment,
    decimal TotalAdjustment,
    decimal FinalMultiplier,
    decimal FinalDailyPrice);

public sealed class DemandCacheEntry
{
    public int Booked { get; set; }
    public int Total { get; set; }
    public decimal Rate { get; set; }

    public DemandCacheEntry()
    {
    }

    public DemandCacheEntry(int booked, int total, decimal rate)
    {
        Booked = booked;
        Total = total;
        Rate = rate;
    }
}
