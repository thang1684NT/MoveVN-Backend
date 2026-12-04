using MoveVN.Application.Modules.Vehicles.DTOs;

namespace MoveVN.Application.Modules.Assistant;

public sealed record AssistantVehicleCard(long Id, string BrandName, string ModelName, short Year,
    string VehicleType, decimal PricePerDay, string? AreaName, string? FeaturedImage)
{
    public decimal? TotalDynamicPrice { get; init; }
    public int? RentalDays { get; init; }
    public string? Description { get; init; }
    public byte? SeatCount { get; init; }
    public string? Transmission { get; init; }
    public string? FuelType { get; init; }
    public string? VariantName { get; init; }
    public string? BodyType { get; init; }
    public string? BikeType { get; init; }
    public string? EngineCapacity { get; init; }
    public string? Drivetrain { get; init; }
    public int? RequiredLicenseClassId { get; init; }
    public string? RequiredLicenseClassCode { get; init; }
    public IReadOnlyList<string> Features { get; init; } = [];
}

public sealed record AssistantVehicleSearchResult(IReadOnlyList<AssistantVehicleCard> Items, int TotalCount,
    int Page, bool HasMore, string LookupStatus, string RetrievalMode, bool AvailabilityChecked,
    DateTime? StartDate, DateTime? EndDate, PublicVehicleAiSearchFilters AppliedFilters, DateTime ObservedAt,
    IReadOnlyList<string>? RelaxedFilters = null, string? FallbackReason = null);
