using System.Text.Json;
using MoveVN.Application.Interfaces;
using MoveVN.Domain.Entities;

namespace MoveVN.Application.Modules.Vehicles.Services;

internal static class VehicleAuditSnapshot
{
    public static async Task<string> CaptureAsync(IVehicleCatalogRepository repository, Vehicle vehicle,
        IEnumerable<int> featureIds, CancellationToken ct)
    {
        var policies = await repository.GetVehicleSurchargePoliciesAsync(vehicle.Id, includeInactive: true, cancellationToken: ct);
        var pricing = await repository.GetVehiclePricingByVehicleIdAsync(vehicle.Id, ct);
        // No images, document files, or technical timestamps in vehicle edit history.
        return JsonSerializer.Serialize(new
        {
            vehicle.OwnerId, vehicle.BrandId, vehicle.ModelId, vehicle.VariantId, vehicle.VehicleType,
            vehicle.LicensePlate, vehicle.Year, vehicle.OdometerKm,
            Description = vehicle.Description?.Trim() ?? "", DescriptionEn = vehicle.DescriptionEn?.Trim() ?? "",
            Address = vehicle.Address.Trim(), vehicle.AreaId, vehicle.Latitude, vehicle.Longitude,
            vehicle.DeliveryFreeRadiusKm, vehicle.DeliveryFeePerKm, vehicle.DeliveryMaxRadiusKm,
            vehicle.PricePerDay, vehicle.DepositPercent, vehicle.SecurityRequiresDeposit, vehicle.SecurityDepositAmount,
            vehicle.Status, FeatureIds = featureIds.Distinct().OrderBy(id => id).ToArray(),
            Pricing = pricing is null ? null : new { pricing.PricingMode, pricing.FixedPricePerDay, pricing.AutoMinPrice, pricing.AutoMaxPrice },
            SurchargePolicies = policies.OrderBy(p => p.Id).Select(p => new
            {
                p.Id, p.FeeType, p.Name, p.Description, p.CalculationMethod, p.UnitPrice, p.IncludedKm,
                p.AllowanceScope, p.LateGraceHours, p.LateDayThresholdHours, p.LateDailyRate, p.MaxAmount, p.IsActive
            }).ToArray()
        });
    }
}
