using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Logging;
using MoveVN.Application.Common.Errors;
using MoveVN.Application.Common.Exceptions;
using MoveVN.Application.Common.Interfaces;
using MoveVN.Application.Common.Models;
using MoveVN.Application.Interfaces;
using MoveVN.Application.Modules.Vehicles.DTOs;
using MoveVN.Application.Modules.Vehicles.Interfaces;
using MoveVN.Domain.Entities;
using MoveVN.Application.Modules.DynamicPricing.Interfaces;

namespace MoveVN.Application.Modules.Vehicles.Services;

public class PublicVehicleService : IPublicVehicleService
{
    private readonly IVehicleCatalogRepository _repository;
    private readonly IUserRepository _userRepository;
    private readonly IDynamicPricingService _dynamicPricingService;
    private readonly ILogger<PublicVehicleService> _logger;

    public PublicVehicleService(
        IVehicleCatalogRepository repository,
        IUserRepository userRepository,
        IDynamicPricingService dynamicPricingService,
        ILogger<PublicVehicleService> logger)
    {
        _repository = repository;
        _userRepository = userRepository;
        _dynamicPricingService = dynamicPricingService;
        _logger = logger;
    }

    public async Task<PagedResult<VehicleListItemResponse>> GetAvailableVehiclesAsync(
        string? type, string? keyword, string? sortBy, int page, int pageSize,
        int? brandId, int? modelId, string? fuelType, string? seatCount,
        string? transmission, string? bodyType, string? bikeType, string? engineCapacity,
        decimal? priceFrom = null, decimal? priceTo = null, string? featureIds = null,
        DateTime? searchStartDate = null, DateTime? searchEndDate = null,
        string? brandIds = null, string? transmissions = null, string? fuelTypes = null,
        string? bodyTypes = null, string? bikeTypes = null, int? areaId = null,
        string? province = null, string? district = null,
        double? customerLatitude = null, double? customerLongitude = null, double? radiusKm = null,
        CancellationToken cancellationToken = default)
    {
        // Values from <input type="datetime-local"> do not contain an offset and
        // ASP.NET binds them as DateTimeKind.Unspecified. Npgsql rejects that kind
        // when it is used against the timestamptz booking columns, so normalize the
        // effective range before both the availability query and pricing calculation.
        var start = AsUtc(searchStartDate ?? DateTime.UtcNow);
        var end = AsUtc(searchEndDate ?? start.AddDays(1));

        var requiresFullPricing = priceFrom.HasValue
            || priceTo.HasValue
            || sortBy is "price_asc" or "price_desc";
        if (!requiresFullPricing)
        {
            var result = await _repository.GetAvailableVehiclesAsync(type, keyword, sortBy, page, pageSize,
                brandId, modelId, fuelType, seatCount, transmission, bodyType, bikeType, engineCapacity,
                null, null, featureIds, start, end,
                brandIds, transmissions, fuelTypes, bodyTypes, bikeTypes, areaId,
                province, district, customerLatitude, customerLongitude, radiusKm, cancellationToken);
            await ApplyDynamicPricingAsync(result.Items, start, end, cancellationToken);
            return result;
        }

        const int batchSize = 50;
        var candidates = new List<VehicleListItemResponse>();
        var batchPage = 1;
        int total;
        do
        {
            var batch = await _repository.GetAvailableVehiclesAsync(type, keyword, null, batchPage, batchSize,
                brandId, modelId, fuelType, seatCount, transmission, bodyType, bikeType, engineCapacity,
                null, null, featureIds, start, end,
                brandIds, transmissions, fuelTypes, bodyTypes, bikeTypes, areaId,
                province, district, customerLatitude, customerLongitude, radiusKm, cancellationToken);
            candidates.AddRange(batch.Items);
            total = batch.TotalCount;
            if (batch.Items.Count == 0) break;
            batchPage++;
        } while (candidates.Count < total);

        await ApplyDynamicPricingAsync(candidates, start, end, cancellationToken);

        var filtered = candidates.AsEnumerable();
        if (priceFrom.HasValue) filtered = filtered.Where(x => x.TotalDynamicPrice >= priceFrom.Value);
        if (priceTo.HasValue) filtered = filtered.Where(x => x.TotalDynamicPrice <= priceTo.Value);
        filtered = sortBy switch
        {
            "price_asc" => filtered.OrderBy(x => x.TotalDynamicPrice),
            "price_desc" => filtered.OrderByDescending(x => x.TotalDynamicPrice),
            "rating_desc" => filtered.OrderByDescending(x => x.AverageRating),
            "distance_asc" => filtered.OrderBy(x => x.DistanceKm ?? double.MaxValue),
            _ => filtered.OrderByDescending(x => x.CreatedAt),
        };

        var pricedItems = filtered.ToList();
        return new PagedResult<VehicleListItemResponse>
        {
            Items = pricedItems.Skip((page - 1) * pageSize).Take(pageSize).ToList(),
            TotalCount = pricedItems.Count,
            Page = page,
            PageSize = pageSize,
        };
    }

    public async Task<VehicleResponse> GetVehicleDetailAsync(long id, CancellationToken cancellationToken = default)
    {
        var vehicle = await _repository.GetVehicleWithDetailsByIdAsync(id, cancellationToken)
            ?? throw new AppException(ErrorCode.VEHICLE_NOT_FOUND);

        if (vehicle.Status != VehicleStatus.Approved)
            throw new AppException(ErrorCode.VEHICLE_NOT_FOUND);

        var features = await _repository.GetVehicleFeatureResponsesAsync(vehicle.Id, cancellationToken);

        var images = await _repository.GetVehicleImageResponsesAsync(vehicle.Id, cancellationToken);
        var surchargePolicies = await _repository.GetVehicleSurchargePolicyResponsesAsync(vehicle.Id, includeInactive: false, cancellationToken: cancellationToken);
        var feeRule = await _repository.GetActivePlatformFeeRuleAsync(vehicle.OwnerId, DateTime.UtcNow, cancellationToken);

        return new VehicleResponse
        {
            Id = vehicle.Id,
            OwnerId = vehicle.OwnerId,
            OwnerName = vehicle.Owner?.FullName ?? "",
            BrandId = vehicle.BrandId,
            BrandName = vehicle.Brand?.Name ?? "",
            ModelId = vehicle.ModelId,
            ModelName = vehicle.Model?.Name ?? "",
            VariantId = vehicle.VariantId,
            VariantName = vehicle.Variant?.Name,
            VehicleType = vehicle.VehicleType,
            Year = vehicle.Year,
            LicensePlate = vehicle.LicensePlate,
            OdometerKm = vehicle.OdometerKm,
            Description = vehicle.Description,
            Address = vehicle.Address,
            AreaId = vehicle.AreaId,
            Latitude = vehicle.Latitude,
            Longitude = vehicle.Longitude,
            AreaName = vehicle.Area is not null ? $"{vehicle.Area.Province} - {vehicle.Area.District}" : null,
            PricingRegionId = vehicle.Area?.PricingRegionId,
            PricingRegionCode = vehicle.Area?.PricingRegion?.Code,
            PricePerDay = vehicle.PricePerDay,
            DepositPercent = vehicle.DepositPercent,
            SecurityRequiresDeposit = vehicle.SecurityRequiresDeposit,
            SecurityDepositAmount = vehicle.SecurityDepositAmount,
            PricingMode = vehicle.Pricing?.PricingMode,
            FixedPricePerDay = vehicle.Pricing?.FixedPricePerDay,
            AutoMinPrice = vehicle.Pricing?.AutoMinPrice,
            AutoMaxPrice = vehicle.Pricing?.AutoMaxPrice,
            CurrentPricePerDay = vehicle.Pricing?.CurrentPricePerDay,
            Status = vehicle.Status,
            FeaturedImage = images.FirstOrDefault(i => i.IsPrimary)?.ImageUrl,
            Images = images,
            Features = features,
            SurchargePolicies = surchargePolicies,
PlatformFeeType = feeRule?.FeeType,
            PlatformFeeValue = feeRule?.FeeValue,
            PlatformFeeMinFee = feeRule?.MinFee,
            PlatformFeeMaxFee = feeRule?.MaxFee,
            BusyPeriods = [],
            CreatedAt = vehicle.CreatedAt,
        };
    }

    public async Task<List<VehicleImageResponse>> GetVehicleImagesAsync(long vehicleId, CancellationToken cancellationToken = default)
        => await _repository.GetVehicleImageResponsesAsync(vehicleId, cancellationToken);

    private async Task ApplyDynamicPricingAsync(
        IEnumerable<VehicleListItemResponse> vehicles,
        DateTime start,
        DateTime end,
        CancellationToken cancellationToken)
    {
        var ids = vehicles.Select(v => v.Id).ToList();
        if (ids.Count == 0)
            return;

        var quotes = await _dynamicPricingService.CreateQuotesBulkAsync(ids, start, end, cancellationToken);
        foreach (var vehicle in vehicles)
        {
            var quote = quotes[vehicle.Id];
            vehicle.TotalDynamicPrice = quote.TotalDynamicPrice;
            vehicle.RentalDays = quote.RentalDays;
            vehicle.AverageDailyPrice = quote.AverageDailyPrice;
            vehicle.PricePerDay = quote.AverageDailyPrice;
        }
    }

    private static DateTime AsUtc(DateTime value) => value.Kind switch
    {
        DateTimeKind.Utc => value,
        DateTimeKind.Local => value.ToUniversalTime(),
        _ => DateTime.SpecifyKind(value, DateTimeKind.Utc),
    };
}
