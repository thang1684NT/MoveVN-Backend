using Microsoft.EntityFrameworkCore;
using MoveVN.Application.Interfaces;
using MoveVN.Application.Modules.DynamicPricing.Interfaces;
using MoveVN.Application.Modules.VehiclePricings.DTOs;

namespace MoveVN.Application.Modules.DynamicPricing.Services;

public sealed class RegionalPriceSyncService : IRegionalPriceSyncService
{
    private readonly IVehicleCatalogRepository _repository;
    private readonly IDynamicPricingCache _cache;

    public RegionalPriceSyncService(IVehicleCatalogRepository repository, IDynamicPricingCache cache)
    {
        _repository = repository;
        _cache = cache;
    }

    public Task SyncModelAsync(int modelId, CancellationToken cancellationToken = default)
        => SyncAsync(modelId, null, null, cancellationToken);

    public Task SyncRegionAsync(int pricingRegionId, CancellationToken cancellationToken = default)
        => SyncAsync(null, pricingRegionId, null, cancellationToken);

    public Task SyncAreaAsync(int areaId, CancellationToken cancellationToken = default)
        => SyncAsync(null, null, areaId, cancellationToken);

    private async Task SyncAsync(int? modelId, int? pricingRegionId, int? areaId, CancellationToken cancellationToken)
    {
        var query =
            from pricing in _repository.VehiclePricings
            join vehicle in _repository.Vehicles on pricing.VehicleId equals vehicle.Id
            join area in _repository.Areas on vehicle.AreaId equals area.Id
            join region in _repository.PricingRegions on area.PricingRegionId equals region.Id
            join modelPrice in _repository.VehicleModelPricings on vehicle.ModelId equals modelPrice.ModelId
            where pricing.PricingMode == PricingModes.Auto
                && (!modelId.HasValue || vehicle.ModelId == modelId.Value)
                && (!pricingRegionId.HasValue || region.Id == pricingRegionId.Value)
                && (!areaId.HasValue || area.Id == areaId.Value)
            select new { pricing, vehicle, region, modelPrice };

        var affected = await query.ToListAsync(cancellationToken);
        var now = DateTime.UtcNow;
        foreach (var item in affected)
        {
            var min = Math.Round(item.modelPrice.SuggestedMinPrice * item.region.Coefficient, 2);
            var @base = Math.Round(item.modelPrice.BasePrice * item.region.Coefficient, 2);
            var max = Math.Round(item.modelPrice.SuggestedMaxPrice * item.region.Coefficient, 2);
            item.pricing.AutoMinPrice = min;
            item.pricing.AutoMaxPrice = max;
            item.pricing.CurrentPricePerDay = Math.Clamp(@base, min, max);
            item.pricing.LastCalculatedAt = now;
            item.pricing.LastUpdatedAt = now;
            item.vehicle.PricePerDay = item.pricing.CurrentPricePerDay;
        }

        if (affected.Count > 0)
            await _repository.SaveChangesAsync(cancellationToken);

        await _cache.RemoveByPrefixAsync("pricing:v1:daily:", cancellationToken);
        await _cache.RemoveByPrefixAsync("pricing:v1:demand:", cancellationToken);
        await _cache.RemoveByPrefixAsync("pricing:v1:quote:", cancellationToken);
    }
}
