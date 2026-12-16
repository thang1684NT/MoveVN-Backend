using Microsoft.Extensions.Caching.Memory;
using MoveVN.Application.Modules.Assistant;
using MoveVN.Application.Modules.Vehicles.Interfaces;

namespace MoveVN.Infrastructure.Services.Assistant;

/// <summary>Only a unique catalog name can become a hard model filter.</summary>
public sealed class AssistantModelResolver(IVehicleCatalogService catalog, IMemoryCache cache) : IAssistantModelResolver
{
    public async Task<AssistantModelIdentity?> ResolveAsync(string? keyword, string vehicleType, CancellationToken ct)
    {
        if (string.IsNullOrWhiteSpace(keyword)) return null;
        var key = AssistantSearchContext.ModelKey(keyword);
        if (key.Length < 2 || !key.Any(char.IsLetter)) return null;
        var index = await cache.GetOrCreateAsync(typeof(AssistantModelResolver), async entry =>
        {
            entry.AbsoluteExpirationRelativeToNow = TimeSpan.FromMinutes(2);
            // Both catalog operations share the current scope. Do not cache listings or availability.
            var brands = await catalog.GetBrandsAsync(null, ct);
            var models = await catalog.GetModelsAsync(null, ct);
            var names = from model in models
                        join brand in brands on model.BrandId equals brand.Id
                        where !string.IsNullOrWhiteSpace(brand.Name) && !string.IsNullOrWhiteSpace(model.Name)
                        from name in new[] { AssistantSearchContext.ModelKey(model.Name), AssistantSearchContext.ModelKey(brand.Name + model.Name) }
                        select (brand.VehicleType, name, Id: new AssistantModelIdentity(brand.Id, model.Id));
            return names.GroupBy(row => (row.VehicleType, row.name))
                .ToDictionary(group => group.Key, group => group.Select(row => row.Id).Distinct().ToArray());
        });
        return index?.GetValueOrDefault((vehicleType, key)) is [var match] ? match : null;
    }
}
