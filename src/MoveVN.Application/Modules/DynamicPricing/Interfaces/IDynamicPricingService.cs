using MoveVN.Application.Modules.DynamicPricing.DTOs;

namespace MoveVN.Application.Modules.DynamicPricing.Interfaces;

public interface IDynamicPricingService
{
    // Backwards-compatible implementations may calculate an uncached preview; production overrides this.
    Task<PricingQuoteResponse> CreateCommitQuoteAsync(long vehicleId, DateTime startDateTime,
        DateTime endDateTime, CancellationToken cancellationToken = default) =>
        CreateQuoteAsync(vehicleId, startDateTime, endDateTime, false, cancellationToken);

    Task<PricingQuoteResponse> CreateQuoteAsync(
        long vehicleId,
        DateTime startDateTime,
        DateTime endDateTime,
        bool persistQuote = true,
        CancellationToken cancellationToken = default);

    /// <summary>
    /// Tính quote cho nhiều xe trong 1 lần gọi với số lượng query gom theo lô.
    /// Kết quả từng xe giống hệt <see cref="CreateQuoteAsync"/> (trừ QuoteId/ExpiresAt vốn ngẫu nhiên).
    /// </summary>
    Task<IReadOnlyDictionary<long, PricingQuoteResponse>> CreateQuotesBulkAsync(
        IReadOnlyCollection<long> vehicleIds,
        DateTime startDateTime,
        DateTime endDateTime,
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
