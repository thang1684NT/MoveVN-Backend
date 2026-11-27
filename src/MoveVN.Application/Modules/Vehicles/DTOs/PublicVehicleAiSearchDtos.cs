using MoveVN.Application.Common.Models;

namespace MoveVN.Application.Modules.Vehicles.DTOs;

public class PublicVehicleAiSearchRequest
{
    [System.Text.Json.Serialization.JsonIgnore]
    public bool FiltersAreAuthoritative { get; set; }
    [System.Text.Json.Serialization.JsonIgnore]
    public string? SemanticQuery { get; set; }
    public string Query { get; set; } = string.Empty;
    public PublicVehicleAiSearchFilters CurrentFilters { get; set; } = new();
    public string? SortBy { get; set; }
    public int Page { get; set; } = 1;
    public int PageSize { get; set; } = 12;
}

public class PublicVehicleAiSearchFilters
{
    public string? Type { get; set; }
    public int? BrandId { get; set; }
    public int? ModelId { get; set; }
    public string? FuelType { get; set; }
    public string? SeatCount { get; set; }
    public string? Transmission { get; set; }
    public string? BodyType { get; set; }
    public string? BikeType { get; set; }
    public string? EngineCapacity { get; set; }
    public decimal? PriceFrom { get; set; }
    public decimal? PriceTo { get; set; }
    public string? FeatureIds { get; set; }
    public DateTime? StartDate { get; set; }
    public DateTime? EndDate { get; set; }
    public string? BrandIds { get; set; }
    public string? Transmissions { get; set; }
    public string? FuelTypes { get; set; }
    public string? BodyTypes { get; set; }
    public string? BikeTypes { get; set; }
    public int? AreaId { get; set; }
    public string? Province { get; set; }
    public string? District { get; set; }
    public double? CustomerLat { get; set; }
    public double? CustomerLng { get; set; }
    public double? RadiusKm { get; set; }
}

public class PublicVehicleAiSearchResponse
{
    public PublicVehicleAiSearchFilters AppliedFilters { get; set; } = new();
    public string SemanticQuery { get; set; } = string.Empty;
    public Dictionary<string, object?> ParsedFilters { get; set; } = [];
    public bool AiMatched { get; set; }
    public int AiCandidateCount { get; set; }
    public string? FallbackReason { get; set; }
    public List<string> RelaxedFilters { get; set; } = [];
    public PagedResult<VehicleListItemResponse> Result { get; set; } = new();
}
