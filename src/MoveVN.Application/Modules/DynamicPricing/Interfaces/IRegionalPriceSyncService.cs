namespace MoveVN.Application.Modules.DynamicPricing.Interfaces;

public interface IRegionalPriceSyncService
{
    Task SyncModelAsync(int modelId, CancellationToken cancellationToken = default);
    Task SyncRegionAsync(int pricingRegionId, CancellationToken cancellationToken = default);
    Task SyncAreaAsync(int areaId, CancellationToken cancellationToken = default);
}
