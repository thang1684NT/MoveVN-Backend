using MoveVN.Application.Modules.DynamicPricing.DTOs;

namespace MoveVN.Application.Modules.DynamicPricing.Interfaces;

public interface IDynamicPricingAuditSink
{
    Task WriteDemandSnapshotAsync(
        int areaId,
        string vehicleType,
        DateOnly rentalDate,
        int bookedVehicleCount,
        int totalEligibleVehicleCount,
        decimal demandRate,
        CancellationToken cancellationToken = default);

    Task WriteCalculationLogAsync(
        PricingQuoteResponse quote,
        int areaId,
        string vehicleType,
        long? bookingId = null,
        CancellationToken cancellationToken = default);
}
