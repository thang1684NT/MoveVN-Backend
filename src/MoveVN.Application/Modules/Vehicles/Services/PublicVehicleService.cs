using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Logging;
using MoveVN.Application.Common.Errors;
using MoveVN.Application.Common.Exceptions;
using MoveVN.Application.Common.Interfaces;
using MoveVN.Application.Common.Models;
using MoveVN.Application.Common.Helpers;
using MoveVN.Application.Interfaces;
using MoveVN.Application.Modules.Vehicles.DTOs;
using MoveVN.Application.Modules.Vehicles.Interfaces;
using MoveVN.Domain.Entities;
using MoveVN.Application.Modules.DynamicPricing.Interfaces;
using System.Text.Json;

namespace MoveVN.Application.Modules.Vehicles.Services;

public class PublicVehicleService : IPublicVehicleService
{
    private readonly IVehicleCatalogRepository _repository;
    private readonly IUserRepository _userRepository;
    private readonly IDynamicPricingService _dynamicPricingService;
    private readonly IAiVehicleSearchClient _aiVehicleSearchClient;
    private readonly ILogger<PublicVehicleService> _logger;

    public PublicVehicleService(
        IVehicleCatalogRepository repository,
        IUserRepository userRepository,
        IDynamicPricingService dynamicPricingService,
        IAiVehicleSearchClient aiVehicleSearchClient,
        ILogger<PublicVehicleService> logger)
    {
        _repository = repository;
        _userRepository = userRepository;
        _dynamicPricingService = dynamicPricingService;
        _aiVehicleSearchClient = aiVehicleSearchClient;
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
        type = VehicleSearchValues.Category(type, "type");
        fuelType = VehicleSearchValues.Category(fuelType, "fuel");
        transmission = VehicleSearchValues.Category(transmission, "transmission", expandAutomatic: true);
        bodyType = VehicleSearchValues.Category(bodyType, "body");
        bikeType = VehicleSearchValues.Category(bikeType, "bike");
        fuelTypes = VehicleSearchValues.Category(fuelTypes, "fuel");
        transmissions = VehicleSearchValues.Category(transmissions, "transmission", expandAutomatic: true);
        bodyTypes = VehicleSearchValues.Category(bodyTypes, "body");
        bikeTypes = VehicleSearchValues.Category(bikeTypes, "bike");
        seatCount = VehicleSearchValues.Seats(seatCount);
        brandIds = VehicleSearchValues.Ids(brandIds);
        featureIds = VehicleSearchValues.Ids(featureIds);
        sortBy = VehicleSearchValues.Sort(sortBy);
        VehicleSearchValues.ValidateRange(priceFrom, priceTo, searchStartDate, searchEndDate);
        // Values from <input type="datetime-local"> do not contain an offset and
        // ASP.NET binds them as DateTimeKind.Unspecified. Npgsql rejects that kind
        // when it is used against the timestamptz booking columns, so normalize the
        // effective range before both the availability query and pricing calculation.
        var start = RentalAvailabilityRules.InputToUtc(searchStartDate ?? DateTime.UtcNow);
        var end = RentalAvailabilityRules.InputToUtc(searchEndDate ?? start.AddDays(1));
        // Undated browsing may use a provisional pricing period, but must not hide
        // cars based on an invented availability period.
        DateTime? availabilityStart = searchStartDate.HasValue && searchEndDate.HasValue ? start : null;
        DateTime? availabilityEnd = availabilityStart.HasValue ? end : null;

        var requiresFullPricing = priceFrom.HasValue
            || priceTo.HasValue
            || sortBy is "price_asc" or "price_desc";
        if (!requiresFullPricing)
        {
            var result = await _repository.GetAvailableVehiclesAsync(type, keyword, sortBy, page, pageSize,
                brandId, modelId, fuelType, seatCount, transmission, bodyType, bikeType, engineCapacity,
                null, null, featureIds, availabilityStart, availabilityEnd,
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
                null, null, featureIds, availabilityStart, availabilityEnd,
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

    public async Task<PublicVehicleDetailResponse> GetVehicleDetailAsync(long id, string? lang = null, CancellationToken cancellationToken = default)
    {
        var vehicle = await _repository.GetVehicleWithDetailsByIdAsync(id, cancellationToken)
            ?? throw new AppException(ErrorCode.VEHICLE_NOT_FOUND);

        if (vehicle.Status != VehicleStatus.Approved || vehicle.ModerationHoldReportId.HasValue || vehicle.Owner?.Status != "Active")
            throw new AppException(ErrorCode.VEHICLE_NOT_FOUND);

        var features = await _repository.GetVehicleFeatureResponsesAsync(vehicle.Id, lang, cancellationToken);

        var images = await _repository.GetVehicleImageResponsesAsync(vehicle.Id, cancellationToken);
        var surchargePolicies = await _repository.GetVehicleSurchargePolicyResponsesAsync(vehicle.Id, includeInactive: false, cancellationToken: cancellationToken);
        var feeRule = await _repository.GetActivePlatformFeeRuleAsync(vehicle.OwnerId, DateTime.UtcNow, cancellationToken);

        var descriptionEn = string.IsNullOrWhiteSpace(vehicle.DescriptionEn) ? null : vehicle.DescriptionEn.Trim();
        var useEnglish = MoveVN.Application.Common.Languages.LanguageResolver.Normalize(lang) == "en" && descriptionEn is not null;

        return new PublicVehicleDetailResponse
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
            Transmission = vehicle.Variant?.Transmission,
            FuelType = vehicle.Variant?.FuelType,
            SeatCount = vehicle.Variant?.SeatCount,
            BodyType = vehicle.Variant?.BodyType,
            BikeType = vehicle.Variant?.BikeType,
            EngineCapacity = vehicle.Variant?.EngineCapacity,
            VehicleType = vehicle.VehicleType,
            Year = vehicle.Year,
            LicensePlate = vehicle.LicensePlate,
            OdometerKm = vehicle.OdometerKm,
            Description = useEnglish ? descriptionEn : vehicle.Description,
            ResolvedLocale = useEnglish ? "en" : "vi",
            Address = vehicle.Address,
            AreaId = vehicle.AreaId,
            Latitude = vehicle.Latitude,
            Longitude = vehicle.Longitude,
            DeliveryFreeRadiusKm = vehicle.DeliveryFreeRadiusKm,
            DeliveryFeePerKm = vehicle.DeliveryFeePerKm,
            DeliveryMaxRadiusKm = vehicle.DeliveryMaxRadiusKm,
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
    {
        if (!await _repository.Vehicles.PublicListings().AnyAsync(v => v.Id == vehicleId, cancellationToken))
            throw new AppException(ErrorCode.VEHICLE_NOT_FOUND);
        return await _repository.GetVehicleImageResponsesAsync(vehicleId, cancellationToken);
    }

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
        var rentalDays = Math.Max(1, (int)Math.Ceiling((end - start).TotalDays));
        foreach (var vehicle in vehicles)
        {
            if (!quotes.TryGetValue(vehicle.Id, out var quote))
            {
                _logger.LogWarning("Missing pricing quote for vehicle {VehicleId}; using base price fallback.", vehicle.Id);
                var fallback = vehicle.PricePerDay > 0m ? vehicle.PricePerDay : 0m;
                vehicle.TotalDynamicPrice = fallback * rentalDays;
                vehicle.RentalDays = rentalDays;
                vehicle.AverageDailyPrice = fallback;
                continue;
            }
            vehicle.TotalDynamicPrice = quote.TotalDynamicPrice;
            vehicle.RentalDays = quote.RentalDays;
            vehicle.AverageDailyPrice = quote.AverageDailyPrice;
            vehicle.PricePerDay = quote.AverageDailyPrice;
        }
    }

    public async Task<PublicVehicleAiSearchResponse> SearchWithAiAsync(
        PublicVehicleAiSearchRequest request,
        CancellationToken cancellationToken = default,
        int maxPageSize = 50)
    {
        var page = Math.Max(1, request.Page);
        var pageSize = Math.Clamp(request.PageSize, 1, Math.Clamp(maxPageSize, 1, 300));
        request.SortBy = VehicleSearchValues.Sort(request.SortBy);
        var current = request.CurrentFilters ?? new PublicVehicleAiSearchFilters();

        // The assistant marks its structured filters as authoritative (the 120b planner
        // already extracted them), but still needs semantic ranking so the list is not a
        // generic filter dump. SemanticQuery lets callers supply the customer's intent
        // (keyword + latest message) for embedding without polluting the SQL keyword filter.
        var semanticQuery = (string.IsNullOrWhiteSpace(request.SemanticQuery) ? request.Query : request.SemanticQuery).Trim();
        MoveVN.Application.Modules.Ai.DTOs.AiParsedVehicleQuery parsed;
        try
        {
            parsed = request.FiltersAreAuthoritative
                ? new MoveVN.Application.Modules.Ai.DTOs.AiParsedVehicleQuery { SemanticQuery = semanticQuery }
                : await _aiVehicleSearchClient.ParseVehicleQueryAsync(request.Query.Trim(), cancellationToken);
        }
        catch (OperationCanceledException) when (cancellationToken.IsCancellationRequested) { throw; }
        catch (Exception)
        {
            _logger.LogWarning("AI query parsing unavailable; using explicit public filters.");
            parsed = new MoveVN.Application.Modules.Ai.DTOs.AiParsedVehicleQuery { SemanticQuery = semanticQuery };
        }
        var applied = MergeAiFilters(current, parsed.Filters);

        var candidateIds = new List<long>();
        var aiSearchSucceeded = false;
        var aiMatched = false;
        string? fallbackReason = null;
        var vectorQuery = request.FiltersAreAuthoritative
            ? semanticQuery
            : (string.IsNullOrWhiteSpace(parsed.SemanticQuery) ? request.Query : parsed.SemanticQuery);
        var rankingFilters = new Dictionary<string, JsonElement>();
        void RankFilter(string key, object? value)
        {
            if (value != null) rankingFilters[key] = JsonSerializer.SerializeToElement(value);
        }
        RankFilter("vehicle_type", applied.Type);
        RankFilter("fuel_type", applied.FuelType);
        RankFilter("transmission", applied.Transmission);
        RankFilter("body_type", applied.BodyType);
        RankFilter("bike_type", applied.BikeType);
        RankFilter("engine_capacity", applied.EngineCapacity);
        if (applied.SeatCount != null)
            RankFilter(applied.SeatCount.StartsWith(">=") ? "seats_min" : "seat_count",
                int.Parse(applied.SeatCount.TrimStart('>', '='), System.Globalization.CultureInfo.InvariantCulture));
        // Public search owns availability and dated dynamic pricing. The vector
        // stage ranks only with the exact same normalized catalog constraints.
        var rankingParsed = new MoveVN.Application.Modules.Ai.DTOs.AiParsedVehicleQuery { SemanticQuery = vectorQuery, Filters = rankingFilters };
        try
        {
            if (!string.IsNullOrWhiteSpace(vectorQuery))
            {
                var aiCandidates = await _aiVehicleSearchClient.SearchVehiclesAsync(
                    new MoveVN.Application.Modules.Ai.DTOs.AiVehicleSearchRequest
                    {
                        Query = vectorQuery,
                        Limit = 20,
                        Parsed = rankingParsed,
                        Filters = new MoveVN.Application.Modules.Ai.DTOs.AiVehicleSearchFilters
                        {
                            Province = applied.Province,
                            District = applied.District,
                            FromDate = applied.StartDate,
                            ToDate = applied.EndDate,
                            CustomerLat = applied.CustomerLat,
                            CustomerLng = applied.CustomerLng,
                            RadiusKm = applied.RadiusKm
                        }
                    },
                    cancellationToken);
                candidateIds = aiCandidates.Items.Select(item => item.VehicleId).Distinct().ToList();
                aiSearchSucceeded = true;
            }
        }
        catch (OperationCanceledException) when (cancellationToken.IsCancellationRequested) { throw; }
        catch (Exception ex)
        {
            _logger.LogWarning(ex, "AI vector candidate search failed; falling back to public filter search.");
            fallbackReason = "AI search failed; showing public filter results.";
        }

        var fetchPage = candidateIds.Count > 0 ? 1 : page;
        var fetchPageSize = candidateIds.Count > 0 ? 500 : pageSize;
        var result = await GetAvailableVehiclesAsync(
            applied.Type,
            // The assistant's raw keyword is a semantic concept (e.g. "xe sang trọng")
            // already embedded into SemanticQuery for vector ranking; applying it as a
            // literal SQL Contains filter would wipe out all vector candidates.
            keyword: null,
            request.SortBy,
            fetchPage,
            fetchPageSize,
            applied.BrandId,
            applied.ModelId,
            applied.FuelType,
            applied.SeatCount,
            applied.Transmission,
            applied.BodyType,
            applied.BikeType,
            engineCapacity: applied.EngineCapacity,
            applied.PriceFrom,
            applied.PriceTo,
            applied.FeatureIds,
            applied.StartDate,
            applied.EndDate,
            applied.BrandIds,
            applied.Transmissions,
            applied.FuelTypes,
            applied.BodyTypes,
            applied.BikeTypes,
            applied.AreaId,
            applied.Province,
            applied.District,
            applied.CustomerLat,
            applied.CustomerLng,
            applied.RadiusKm,
            cancellationToken);

        if (candidateIds.Count > 0)
        {
            var rank = candidateIds
                .Select((id, index) => new { id, index })
                .ToDictionary(item => item.id, item => item.index);
            var ordered = result.Items
                .Where(item => rank.ContainsKey(item.Id))
                .OrderBy(item => rank[item.Id])
                .ToList();

            if (ordered.Count > 0)
            {
                aiMatched = true;
                result = new PagedResult<VehicleListItemResponse>
                {
                    Items = ordered.Skip((page - 1) * pageSize).Take(pageSize).ToList(),
                    TotalCount = ordered.Count,
                    Page = page,
                    PageSize = pageSize
                };
            }
            else
            {
                fallbackReason = "No AI candidates matched the public vehicle filters.";
                _logger.LogInformation(
                    "AI vector candidates did not match public vehicle filters; returning public filter results. CandidateCount={CandidateCount}",
                    candidateIds.Count);
            }
        }
        else if (aiSearchSucceeded)
        {
            fallbackReason = "AI search returned no candidates.";
        }

        // Soft relaxation: strict filters found nothing, so automatically widen
        // the search instead of returning empty. Dates are hard (availability);
        // price, location and vehicle specs are soft. The relaxed list is
        // disclosed so the assistant can say what was widened.
        var relaxed = new List<string>();
        if (result.Items.Count == 0 && page == 1 && !request.FiltersAreAuthoritative)
        {
            var widened = await RelaxAsync(applied, relaxed,
                "Không có xe đúng 100% điều kiện, đã tự nới: ", cancellationToken);
            if (widened != null)
            {
                result = widened;
                fallbackReason = (fallbackReason == null ? "" : fallbackReason + " ")
                    + "Không có xe đúng 100% điều kiện, đã tự nới: " + string.Join(", ", relaxed) + ".";
            }
        }

        return new PublicVehicleAiSearchResponse
        {
            AppliedFilters = applied,
            SemanticQuery = parsed.SemanticQuery,
            ParsedFilters = parsed.Filters.ToDictionary(
                item => item.Key,
                item => JsonElementToObject(item.Value)),
            AiMatched = aiMatched,
            AiCandidateCount = candidateIds.Count,
            FallbackReason = fallbackReason,
            RelaxedFilters = relaxed,
            Result = result
        };
    }

    private async Task<PagedResult<VehicleListItemResponse>?> RelaxAsync(
        PublicVehicleAiSearchFilters applied, List<string> relaxed, string _prefix,
        CancellationToken cancellationToken)
    {
        var steps = new List<(string Label, Action<PublicVehicleAiSearchFilters> Widen)>();
        if (applied.PriceFrom.HasValue || applied.PriceTo.HasValue)
            steps.Add(("giá", f => { f.PriceFrom = null; f.PriceTo = null; }));
        if (!string.IsNullOrWhiteSpace(applied.Province) || !string.IsNullOrWhiteSpace(applied.District)
            || applied.AreaId.HasValue || applied.CustomerLat.HasValue)
            steps.Add(("khu vực", f => { f.Province = null; f.District = null; f.AreaId = null;
                f.CustomerLat = null; f.CustomerLng = null; f.RadiusKm = null; }));
        if (!string.IsNullOrWhiteSpace(applied.Type) || !string.IsNullOrWhiteSpace(applied.FuelType)
            || !string.IsNullOrWhiteSpace(applied.SeatCount) || !string.IsNullOrWhiteSpace(applied.Transmission)
            || !string.IsNullOrWhiteSpace(applied.BodyType) || !string.IsNullOrWhiteSpace(applied.BikeType)
            || !string.IsNullOrWhiteSpace(applied.FeatureIds))
            steps.Add(("loại xe", f => { f.Type = null; f.FuelType = null; f.SeatCount = null; f.Transmission = null;
                f.BodyType = null; f.BikeType = null; f.Transmissions = null; f.FuelTypes = null;
                f.BodyTypes = null; f.BikeTypes = null; f.FeatureIds = null; f.BrandIds = null; }));
        // Accumulate widening: step N keeps step N-1's relaxation.
        var trial = applied;
        foreach (var (label, widen) in steps)
        {
            trial = CloneFilters(trial);
            widen(trial);
            var attempt = await GetAvailableVehiclesAsync(
                trial.Type, keyword: null, sortBy: null, page: 1, pageSize: 12,
                trial.BrandId, trial.ModelId, trial.FuelType, trial.SeatCount, trial.Transmission,
                trial.BodyType, trial.BikeType, engineCapacity: null, priceFrom: null, priceTo: null,
                trial.FeatureIds, trial.StartDate, trial.EndDate, trial.BrandIds, trial.Transmissions,
                trial.FuelTypes, trial.BodyTypes, trial.BikeTypes, trial.AreaId, trial.Province,
                trial.District, trial.CustomerLat, trial.CustomerLng, trial.RadiusKm, cancellationToken);
            relaxed.Add(label);
            if (attempt.Items.Count > 0)
            {
                _logger.LogInformation("Assistant search relaxed {Filters} and found {Count} vehicles.",
                    string.Join(",", relaxed), attempt.TotalCount);
                return attempt;
            }
        }
        relaxed.Clear();
        return null;
    }

    private static PublicVehicleAiSearchFilters CloneFilters(PublicVehicleAiSearchFilters source) => new()
    {
        Type = source.Type, BrandId = source.BrandId, ModelId = source.ModelId,
        FuelType = source.FuelType, SeatCount = source.SeatCount, Transmission = source.Transmission,
        BodyType = source.BodyType, BikeType = source.BikeType, PriceFrom = source.PriceFrom,
        PriceTo = source.PriceTo, FeatureIds = source.FeatureIds, StartDate = source.StartDate,
        EndDate = source.EndDate, BrandIds = source.BrandIds, Transmissions = source.Transmissions,
        FuelTypes = source.FuelTypes, BodyTypes = source.BodyTypes, BikeTypes = source.BikeTypes,
        AreaId = source.AreaId, Province = source.Province, District = source.District,
        CustomerLat = source.CustomerLat, CustomerLng = source.CustomerLng, RadiusKm = source.RadiusKm
    };

    private static PublicVehicleAiSearchFilters MergeAiFilters(
        PublicVehicleAiSearchFilters current,
        Dictionary<string, JsonElement> parsed)
    {
        var parsedProvince = NormalizeProvince(GetString(parsed, "province") ?? GetString(parsed, "pickup_city"));
        var hasParsedProvince = !string.IsNullOrWhiteSpace(parsedProvince);
        var hasParsedDistrict = TryParsedValue(parsed, "district", out _);
        var parsedDistrict = GetString(parsed, "district");
        var hasParsedLocation = hasParsedProvince || hasParsedDistrict;

        var applied = new PublicVehicleAiSearchFilters
        {
            Type = GetString(parsed, "vehicle_type") ?? current.Type,
            BrandId = current.BrandId,
            ModelId = current.ModelId,
            FuelType = GetString(parsed, "fuel_type") ?? current.FuelType,
            SeatCount = GetInt(parsed, "seat_count")?.ToString() ?? GetInt(parsed, "seats_min")?.ToString() ?? current.SeatCount,
            Transmission = GetString(parsed, "transmission") ?? current.Transmission,
            BodyType = GetString(parsed, "body_type") ?? current.BodyType,
            BikeType = GetString(parsed, "bike_type") ?? current.BikeType,
            EngineCapacity = GetString(parsed, "engine_capacity") ?? current.EngineCapacity,
            PriceFrom = GetDecimal(parsed, "price_min") ?? GetDecimal(parsed, "price_from") ?? current.PriceFrom,
            PriceTo = GetDecimal(parsed, "price_max") ?? GetDecimal(parsed, "price_to") ?? current.PriceTo,
            FeatureIds = current.FeatureIds,
            StartDate = MergeDate(current.StartDate, GetString(parsed, "start_date")),
            EndDate = MergeDate(current.EndDate, GetString(parsed, "end_date")),
            BrandIds = current.BrandIds,
            Transmissions = current.Transmissions,
            FuelTypes = current.FuelTypes,
            BodyTypes = current.BodyTypes,
            BikeTypes = current.BikeTypes,
            AreaId = hasParsedLocation ? null : current.AreaId,
            Province = parsedProvince ?? NormalizeProvince(current.Province),
            District = hasParsedDistrict ? parsedDistrict : hasParsedProvince ? null : current.District,
            CustomerLat = hasParsedLocation ? null : current.CustomerLat,
            CustomerLng = hasParsedLocation ? null : current.CustomerLng,
            RadiusKm = hasParsedLocation ? null : current.RadiusKm
        };

        return VehicleSearchValues.Normalize(applied);
    }

    private static DateTime? MergeDate(DateTime? current, string? parsedDate)
    {
        if (string.IsNullOrWhiteSpace(parsedDate))
            return current;
        if (DateOnly.TryParseExact(parsedDate, "yyyy-MM-dd", System.Globalization.CultureInfo.InvariantCulture,
            System.Globalization.DateTimeStyles.None, out var day))
        {
            var time = current.HasValue ? RentalAvailabilityRules.InputToUtc(current.Value).AddHours(7).TimeOfDay : TimeSpan.FromHours(8);
            return RentalAvailabilityRules.InputToUtc(day.ToDateTime(TimeOnly.FromTimeSpan(time)));
        }
        if (System.Text.RegularExpressions.Regex.IsMatch(parsedDate, @"(?:Z|[+-]\d{2}:\d{2})$", System.Text.RegularExpressions.RegexOptions.IgnoreCase)
            && DateTimeOffset.TryParse(parsedDate, System.Globalization.CultureInfo.InvariantCulture, System.Globalization.DateTimeStyles.None, out var offset))
            return offset.UtcDateTime;
        if (DateTime.TryParse(parsedDate, System.Globalization.CultureInfo.InvariantCulture, System.Globalization.DateTimeStyles.None, out var local))
            return RentalAvailabilityRules.InputToUtc(DateTime.SpecifyKind(local, DateTimeKind.Unspecified));
        throw new ValidationException(["Ngày thuê chưa hợp lệ; vui lòng cung cấp ngày nhận và trả rõ ràng."]);
    }

    private static string? GetString(Dictionary<string, JsonElement> parsed, string key)
    {
        if (!TryParsedValue(parsed, key, out var value))
            return null;
        return value.ValueKind switch
        {
            JsonValueKind.String => value.GetString(),
            JsonValueKind.Number => value.ToString(),
            JsonValueKind.Null or JsonValueKind.Undefined => null,
            _ => throw new ValidationException([$"Giá trị bộ lọc {key} chưa hợp lệ."])
        };
    }

    private static bool TryParsedValue(Dictionary<string, JsonElement> parsed, string key, out JsonElement value)
    {
        if (parsed.TryGetValue(key, out value)) return true;
        static string Name(string text) => text.Replace("_", "").Replace("-", "").ToLowerInvariant();
        foreach (var item in parsed)
            if (Name(item.Key) == Name(key)) { value = item.Value; return true; }
        value = default;
        return false;
    }

    private static int? GetInt(Dictionary<string, JsonElement> parsed, string key)
    {
        if (!TryParsedValue(parsed, key, out var value) || value.ValueKind is JsonValueKind.Null or JsonValueKind.Undefined)
            return null;
        if (value.ValueKind == JsonValueKind.Number && value.TryGetInt32(out var number))
            return number;
        if (int.TryParse(GetString(parsed, key), System.Globalization.NumberStyles.Integer, System.Globalization.CultureInfo.InvariantCulture, out var parsedNumber)) return parsedNumber;
        throw new ValidationException([$"Bộ lọc {key} phải là số nguyên hợp lệ."]);
    }

    private static decimal? GetDecimal(Dictionary<string, JsonElement> parsed, string key)
    {
        if (!TryParsedValue(parsed, key, out var value) || value.ValueKind is JsonValueKind.Null or JsonValueKind.Undefined)
            return null;
        if (value.ValueKind == JsonValueKind.Number && value.TryGetDecimal(out var number))
            return number;
        if (decimal.TryParse(GetString(parsed, key), System.Globalization.NumberStyles.Number, System.Globalization.CultureInfo.InvariantCulture, out var parsedNumber)) return parsedNumber;
        throw new ValidationException([$"Bộ lọc giá {key} phải là số tiền VND hợp lệ."]);
    }

    private static string? NormalizeProvince(string? value)
    {
        if (string.IsNullOrWhiteSpace(value))
            return null;

        var normalized = value.Trim();
        var ascii = RemoveVietnameseTone(normalized).ToLowerInvariant();
        ascii = ascii.Replace(".", string.Empty).Replace("-", " ");
        ascii = string.Join(' ', ascii.Split(' ', StringSplitOptions.RemoveEmptyEntries));

        if (ascii.Contains("sai gon") || ascii.Contains("saigon") || ascii.Contains("hcm") || ascii.Contains("ho chi minh"))
            return "Thành phố Hồ Chí Minh";
        if (ascii.Contains("da nang") || ascii.Contains("danang"))
            return "Thành phố Đà Nẵng";
        if (ascii.Contains("ha noi") || ascii.Contains("hanoi"))
            return "Thành phố Hà Nội";
        if (ascii.Contains("hai phong") || ascii.Contains("haiphong"))
            return "Thành phố Hải Phòng";
        if (ascii.Contains("hue") || ascii.Contains("thua thien hue"))
            return "Thành phố Huế";
        if (ascii.Contains("can tho") || ascii.Contains("cantho"))
            return "Thành phố Cần Thơ";

        return normalized;
    }

    private static string RemoveVietnameseTone(string value)
    {
        var normalized = value.Normalize(System.Text.NormalizationForm.FormD);
        var builder = new System.Text.StringBuilder(normalized.Length);
        foreach (var character in normalized)
        {
            var category = System.Globalization.CharUnicodeInfo.GetUnicodeCategory(character);
            if (category != System.Globalization.UnicodeCategory.NonSpacingMark)
                builder.Append(character);
        }

        return builder.ToString().Normalize(System.Text.NormalizationForm.FormC);
    }

    private static object? JsonElementToObject(JsonElement value)
    {
        return value.ValueKind switch
        {
            JsonValueKind.String => value.GetString(),
            JsonValueKind.Number when value.TryGetInt64(out var number) => number,
            JsonValueKind.Number when value.TryGetDecimal(out var decimalNumber) => decimalNumber,
            JsonValueKind.True => true,
            JsonValueKind.False => false,
            JsonValueKind.Null => null,
            _ => value.ToString()
        };
    }
}
