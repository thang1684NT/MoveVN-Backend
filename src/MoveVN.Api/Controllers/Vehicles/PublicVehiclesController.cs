using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.RateLimiting;
using MoveVN.Application.Common.Models;
using MoveVN.Application.Interfaces;
using MoveVN.Application.Modules.Vehicles.DTOs;
using MoveVN.Application.Modules.Vehicles.Interfaces;
using MoveVN.Application.Modules.DynamicPricing.DTOs;
using MoveVN.Application.Modules.DynamicPricing.Interfaces;

namespace MoveVN.Api.Controllers.Vehicles;

[AllowAnonymous]
[EnableRateLimiting("PublicVehicleSearch")]
[Route("api/public/vehicles")]
public class PublicVehiclesController : BaseApiController
{
    private readonly IPublicVehicleService _publicVehicleService;
    private readonly IVehicleCatalogRepository _vehicleCatalogRepository;
    private readonly IDynamicPricingService _dynamicPricingService;

    public PublicVehiclesController(IPublicVehicleService publicVehicleService, IVehicleCatalogRepository vehicleCatalogRepository, IDynamicPricingService dynamicPricingService)
    {
        _publicVehicleService = publicVehicleService;
        _vehicleCatalogRepository = vehicleCatalogRepository;
        _dynamicPricingService = dynamicPricingService;
    }

    [HttpGet]
    public async Task<ActionResult<ApiResponse<PagedResult<VehicleListItemResponse>>>> GetAvailableVehicles(
        [FromQuery] string? type,
        [FromQuery] string? keyword,
        [FromQuery] string? sortBy,
        [FromQuery] int page = 1,
        [FromQuery] int pageSize = 12,
        [FromQuery] int? brandId = null,
        [FromQuery] int? modelId = null,
        [FromQuery] string? fuelType = null,
        [FromQuery] string? seatCount = null,
        [FromQuery] string? transmission = null,
        [FromQuery] string? bodyType = null,
        [FromQuery] string? bikeType = null,
        [FromQuery] string? engineCapacity = null,
        [FromQuery] decimal? priceFrom = null,
        [FromQuery] decimal? priceTo = null,
        [FromQuery] decimal? minPrice = null,
        [FromQuery] decimal? maxPrice = null,
        [FromQuery] string? featureIds = null,
        [FromQuery] DateTime? searchStartDate = null,
        [FromQuery] DateTime? searchEndDate = null,
        [FromQuery] DateTime? startDate = null,
        [FromQuery] DateTime? endDate = null,
        [FromQuery] string? brandIds = null,
        [FromQuery] string? transmissions = null,
        [FromQuery] string? fuelTypes = null,
        [FromQuery] string? bodyTypes = null,
        [FromQuery] string? bikeTypes = null,
        [FromQuery] int? areaId = null,
        [FromQuery] string? province = null,
        [FromQuery] string? district = null,
        [FromQuery] double? customerLat = null,
        [FromQuery] double? customerLng = null,
        [FromQuery] double? radiusKm = null,
        CancellationToken cancellationToken = default)
    {
        page = Math.Max(1, page);
        pageSize = Math.Clamp(pageSize, 1, 50);

        var effectiveStartDate = searchStartDate ?? startDate;
        var effectiveEndDate = searchEndDate ?? endDate;
        if (effectiveStartDate.HasValue && effectiveEndDate.HasValue && effectiveStartDate >= effectiveEndDate)
            return BadRequest(ApiResponse<PagedResult<VehicleListItemResponse>>.Failed("INVALID_DATE_RANGE", "Start date must be before end date"));
        if (customerLat is < -90 or > 90)
            return BadRequest(ApiResponse<PagedResult<VehicleListItemResponse>>.Failed("INVALID_CUSTOMER_LATITUDE", "customerLat must be between -90 and 90"));
        if (customerLng is < -180 or > 180)
            return BadRequest(ApiResponse<PagedResult<VehicleListItemResponse>>.Failed("INVALID_CUSTOMER_LONGITUDE", "customerLng must be between -180 and 180"));
        if (radiusKm is <= 0 or > 200)
            return BadRequest(ApiResponse<PagedResult<VehicleListItemResponse>>.Failed("INVALID_RADIUS_KM", "radiusKm must be greater than 0 and less than or equal to 200"));
        if ((customerLat.HasValue || customerLng.HasValue || radiusKm.HasValue) && !(customerLat.HasValue && customerLng.HasValue))
            return BadRequest(ApiResponse<PagedResult<VehicleListItemResponse>>.Failed("INVALID_LOCATION_FILTER", "customerLat and customerLng are required when filtering by location"));

        var result = await _publicVehicleService.GetAvailableVehiclesAsync(
            type, keyword, sortBy, page, pageSize,
            brandId, modelId, fuelType, seatCount,
            transmission, bodyType, bikeType, engineCapacity,
            priceFrom ?? minPrice, priceTo ?? maxPrice, featureIds, effectiveStartDate, effectiveEndDate,
            brandIds, transmissions, fuelTypes, bodyTypes, bikeTypes,
            areaId, province, district, customerLat, customerLng, radiusKm, cancellationToken);
        return Success(result);
    }

    [HttpGet("{id}/availability")]
    public async Task<ActionResult<ApiResponse<VehicleAvailabilityResponse>>> GetAvailability(
        long id,
        CancellationToken cancellationToken = default)
    {
        var periods = await _vehicleCatalogRepository.GetVehicleBusyPeriodsAsync(id, cancellationToken);
        return Success(new VehicleAvailabilityResponse { VehicleId = id, BusyPeriods = periods });
    }

    [HttpPost("{id:long}/pricing-quote")]
    public async Task<ActionResult<ApiResponse<PricingQuoteResponse>>> CreatePricingQuote(
        long id,
        PricingQuoteRequest request,
        CancellationToken cancellationToken = default)
    {
        var result = await _dynamicPricingService.CreateQuoteAsync(
            id,
            request.StartDateTime,
            request.EndDateTime,
            persistQuote: true,
            cancellationToken);
        return Success(result);
    }

    [HttpGet("{id}")]
    public async Task<ActionResult<ApiResponse<VehicleResponse>>> GetVehicleDetail(
        long id,
        CancellationToken cancellationToken = default)
    {
        var result = await _publicVehicleService.GetVehicleDetailAsync(id, cancellationToken);
        return Success(result);
    }

    [HttpGet("{id}/images")]
    public async Task<ActionResult<ApiResponse<List<VehicleImageResponse>>>> GetVehicleImages(
        long id,
        CancellationToken cancellationToken = default)
    {
        var result = await _publicVehicleService.GetVehicleImagesAsync(id, cancellationToken);
        return Success(result);
    }
}
