using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.RateLimiting;
using Microsoft.EntityFrameworkCore;
using MoveVN.Application.Common.Errors;
using MoveVN.Application.Common.Exceptions;
using MoveVN.Application.Modules.Vehicles.Services;
using MoveVN.Application.Common.Interfaces;
using MoveVN.Application.Common.Models;
using MoveVN.Application.Interfaces;
using MoveVN.Application.Modules.Ai.DTOs;
using MoveVN.Application.Modules.Auth.Interfaces;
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
    private readonly IAiVehicleSearchClient _aiVehicleSearchClient;
    private readonly ICurrentUserContext _currentUserContext;

    public PublicVehiclesController(
        IPublicVehicleService publicVehicleService,
        IVehicleCatalogRepository vehicleCatalogRepository,
        IDynamicPricingService dynamicPricingService,
        IAiVehicleSearchClient aiVehicleSearchClient,
        ICurrentUserContext currentUserContext)
    {
        _publicVehicleService = publicVehicleService;
        _vehicleCatalogRepository = vehicleCatalogRepository;
        _dynamicPricingService = dynamicPricingService;
        _aiVehicleSearchClient = aiVehicleSearchClient;
        _currentUserContext = currentUserContext;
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

    [HttpGet("map")]
    public async Task<ActionResult<ApiResponse<PagedResult<VehicleListItemResponse>>>> GetMapVehicles(
        [FromQuery] PublicVehicleMapSearchRequest request,
        CancellationToken cancellationToken = default)
    {
        var start = request.SearchStartDate ?? request.StartDate;
        var end = request.SearchEndDate ?? request.EndDate;
        if (start.HasValue && end.HasValue && start >= end)
            return BadRequest(ApiResponse<PagedResult<VehicleListItemResponse>>.Failed("INVALID_DATE_RANGE", "Start date must be before end date"));
        if (request.CustomerLat is < -90 or > 90)
            return BadRequest(ApiResponse<PagedResult<VehicleListItemResponse>>.Failed("INVALID_CUSTOMER_LATITUDE", "customerLat must be between -90 and 90"));
        if (request.CustomerLng is < -180 or > 180)
            return BadRequest(ApiResponse<PagedResult<VehicleListItemResponse>>.Failed("INVALID_CUSTOMER_LONGITUDE", "customerLng must be between -180 and 180"));
        if (request.RadiusKm is <= 0 or > 200)
            return BadRequest(ApiResponse<PagedResult<VehicleListItemResponse>>.Failed("INVALID_RADIUS_KM", "radiusKm must be greater than 0 and less than or equal to 200"));
        if ((request.CustomerLat.HasValue || request.CustomerLng.HasValue || request.RadiusKm.HasValue)
            && !(request.CustomerLat.HasValue && request.CustomerLng.HasValue))
            return BadRequest(ApiResponse<PagedResult<VehicleListItemResponse>>.Failed("INVALID_LOCATION_FILTER", "customerLat and customerLng are required when filtering by location"));

        var result = await _publicVehicleService.GetAvailableVehiclesAsync(
            request.Type, request.Keyword, request.SortBy, 1, 300,
            request.BrandId, request.ModelId, request.FuelType, request.SeatCount,
            request.Transmission, request.BodyType, request.BikeType, request.EngineCapacity,
            request.PriceFrom ?? request.MinPrice, request.PriceTo ?? request.MaxPrice, request.FeatureIds,
            start, end, request.BrandIds, request.Transmissions, request.FuelTypes,
            request.BodyTypes, request.BikeTypes, request.AreaId, request.Province,
            request.District, request.CustomerLat, request.CustomerLng, request.RadiusKm, cancellationToken);
        return Success(result);
    }

    [HttpPost("ai-filter-map")]
    public async Task<ActionResult<ApiResponse<PublicVehicleAiSearchResponse>>> AiFilterMap(
        PublicVehicleAiSearchRequest request,
        CancellationToken cancellationToken = default)
    {
        if (string.IsNullOrWhiteSpace(request.Query))
            return BadRequest(ApiResponse<PublicVehicleAiSearchResponse>.Failed("INVALID_QUERY", "Query is required."));
        if (request.CurrentFilters.StartDate.HasValue
            && request.CurrentFilters.EndDate.HasValue
            && request.CurrentFilters.StartDate >= request.CurrentFilters.EndDate)
            return BadRequest(ApiResponse<PublicVehicleAiSearchResponse>.Failed("INVALID_DATE_RANGE", "Start date must be before end date."));

        request.Page = 1;
        request.PageSize = 300;
        return Success(await _publicVehicleService.SearchWithAiAsync(request, cancellationToken, maxPageSize: 300));
    }

    [HttpPost("ai-filter-search")]
    public async Task<ActionResult<ApiResponse<PublicVehicleAiSearchResponse>>> AiFilterSearch(
        PublicVehicleAiSearchRequest request,
        CancellationToken cancellationToken = default)
    {
        if (string.IsNullOrWhiteSpace(request.Query))
        {
            return BadRequest(ApiResponse<PublicVehicleAiSearchResponse>.Failed("INVALID_QUERY", "Query is required."));
        }

        request.Page = Math.Max(1, request.Page);
        request.PageSize = Math.Clamp(request.PageSize, 1, 50);

        if (request.CurrentFilters.StartDate.HasValue
            && request.CurrentFilters.EndDate.HasValue
            && request.CurrentFilters.StartDate >= request.CurrentFilters.EndDate)
        {
            return BadRequest(ApiResponse<PublicVehicleAiSearchResponse>.Failed("INVALID_DATE_RANGE", "Start date must be before end date."));
        }

        var result = await _publicVehicleService.SearchWithAiAsync(request, cancellationToken);
        return Success(result);
    }

    [HttpPost("smart-search")]
    public async Task<ActionResult<ApiResponse<AiVehicleSearchResponse>>> SmartSearch(
        SmartVehicleSearchRequest request,
        CancellationToken cancellationToken = default)
    {
        if (string.IsNullOrWhiteSpace(request.Query))
        {
            return BadRequest(ApiResponse<AiVehicleSearchResponse>.Failed("INVALID_QUERY", "Query is required."));
        }

        if (request.FromDate.HasValue && request.ToDate.HasValue && request.FromDate >= request.ToDate)
        {
            return BadRequest(ApiResponse<AiVehicleSearchResponse>.Failed("INVALID_DATE_RANGE", "From date must be before to date."));
        }

        if (request.CustomerLat is < -90 or > 90)
        {
            return BadRequest(ApiResponse<AiVehicleSearchResponse>.Failed("INVALID_CUSTOMER_LATITUDE", "customerLat must be between -90 and 90."));
        }

        if (request.CustomerLng is < -180 or > 180)
        {
            return BadRequest(ApiResponse<AiVehicleSearchResponse>.Failed("INVALID_CUSTOMER_LONGITUDE", "customerLng must be between -180 and 180."));
        }

        if (request.RadiusKm is <= 0 or > 200)
        {
            return BadRequest(ApiResponse<AiVehicleSearchResponse>.Failed("INVALID_RADIUS_KM", "radiusKm must be greater than 0 and less than or equal to 200."));
        }

        var aiRequest = new AiVehicleSearchRequest
        {
            UserId = _currentUserContext.UserId,
            Query = request.Query.Trim(),
            Limit = Math.Clamp(request.Limit, 1, 50),
            Filters = new AiVehicleSearchFilters
            {
                PickupCity = request.PickupCity,
                Province = request.Province,
                District = request.District,
                FromDate = request.FromDate,
                ToDate = request.ToDate,
                CustomerLat = request.CustomerLat,
                CustomerLng = request.CustomerLng,
                RadiusKm = request.RadiusKm
            }
        };

        var result = await _aiVehicleSearchClient.SearchVehiclesAsync(aiRequest, cancellationToken);
        var candidateIds = result.Items.Select(item => item.VehicleId).ToArray();
        if (candidateIds.Length > 0)
        {
            var visibleIds = await _vehicleCatalogRepository.Vehicles.PublicListings()
                .Where(v => candidateIds.Contains(v.Id)).Select(v => v.Id).ToListAsync(cancellationToken);
            var visible = visibleIds.ToHashSet();
            result.Items.RemoveAll(item => !visible.Contains(item.VehicleId));
        }
        return Success(result);
    }

    [HttpGet("{id}/availability")]
    public async Task<ActionResult<ApiResponse<VehicleAvailabilityResponse>>> GetAvailability(
        long id,
        CancellationToken cancellationToken = default)
    {
        await EnsurePublicVehicleAsync(id, cancellationToken);
        var periods = await _vehicleCatalogRepository.GetVehicleBusyPeriodsAsync(id, cancellationToken);
        return Success(new VehicleAvailabilityResponse { VehicleId = id, BusyPeriods = periods });
    }

    [HttpPost("{id:long}/pricing-quote")]
    public async Task<ActionResult<ApiResponse<PricingQuoteResponse>>> CreatePricingQuote(
        long id,
        PricingQuoteRequest request,
        CancellationToken cancellationToken = default)
    {
        await EnsurePublicVehicleAsync(id, cancellationToken);
        var result = await _dynamicPricingService.CreateQuoteAsync(
            id,
            request.StartDateTime,
            request.EndDateTime,
            persistQuote: true,
            cancellationToken);
        return Success(result);
    }

    private async Task EnsurePublicVehicleAsync(long id, CancellationToken ct)
    {
        if (!await _vehicleCatalogRepository.Vehicles.PublicListings().AnyAsync(v => v.Id == id, ct))
            throw new AppException(ErrorCode.VEHICLE_NOT_FOUND);
    }

    [HttpGet("{id}")]
    public async Task<ActionResult<ApiResponse<PublicVehicleDetailResponse>>> GetVehicleDetail(
        long id,
        [FromQuery] string? lang,
        CancellationToken cancellationToken = default)
    {
        var effectiveLang = MoveVN.Api.Extensions.LangResolver.Resolve(Request, lang);

        var result = await _publicVehicleService.GetVehicleDetailAsync(id, effectiveLang, cancellationToken);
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
