using MoveVN.Application.Modules.DynamicPricing.DTOs;
using MoveVN.Application.Modules.DynamicPricing.Interfaces;

namespace MoveVN.Tests;

/// <summary>
/// Deterministic pricing double for promotion tests. Promotion preview now refuses
/// to trust a client-supplied amount, so tests must provide a server quote.
/// </summary>
internal sealed class PromotionPricingStub(decimal totalDynamicPrice = 300_000m, int rentalDays = 1)
    : IDynamicPricingService
{
    public Task<PricingQuoteResponse> CreateQuoteAsync(
        long vehicleId,
        DateTime startDateTime,
        DateTime endDateTime,
        bool persistQuote = true,
        CancellationToken cancellationToken = default)
        => Task.FromResult(new PricingQuoteResponse
        {
            QuoteId = "quote-promotion-test",
            VehicleId = vehicleId,
            StartDateTime = startDateTime,
            EndDateTime = endDateTime,
            TotalDynamicPrice = totalDynamicPrice,
            RentalDays = rentalDays,
        });

    public Task<IReadOnlyDictionary<long, PricingQuoteResponse>> CreateQuotesBulkAsync(
        IReadOnlyCollection<long> vehicleIds,
        DateTime startDateTime,
        DateTime endDateTime,
        CancellationToken cancellationToken = default)
        => throw new NotSupportedException();

    public Task<PricingQuoteResponse?> GetQuoteAsync(string quoteId, CancellationToken cancellationToken = default)
        => throw new NotSupportedException();

    public Task InvalidateAsync(
        long vehicleId,
        int? areaId,
        string vehicleType,
        DateTime startDateTime,
        DateTime endDateTime,
        CancellationToken cancellationToken = default)
        => Task.CompletedTask;
}
