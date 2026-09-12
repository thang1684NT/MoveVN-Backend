using MoveVN.Application.Modules.DynamicPricing.DTOs;

namespace MoveVN.Application.Modules.DynamicPricing.Interfaces;

public interface IDynamicPricingService
{
    Task<PricingQuoteResponse> CreateQuoteAsync(
        long vehicleId,
        DateTime startDateTime,
        DateTime endDateTime,
        bool persistQuote = true,
        CancellationToken cancellationToken = default);

    Task<PricingQuoteResponse?> GetQuoteAsync(string quoteId, CancellationToken cancellationToken = default);

    Task InvalidateAsync(
        long vehicleId,
        int? areaId,
        string vehicleType,
        DateTime startDateTime,
        DateTime endDateTime,
        CancellationToken cancellationToken = default);
}
