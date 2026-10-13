namespace MoveVN.Application.Modules.Vehicles.DTOs;

public class PublicVehicleMapSearchRequest
{
    public string? Type { get; set; }
    public string? Keyword { get; set; }
    public string? SortBy { get; set; }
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
    public decimal? MinPrice { get; set; }
    public decimal? MaxPrice { get; set; }
    public string? FeatureIds { get; set; }
    public DateTime? SearchStartDate { get; set; }
    public DateTime? SearchEndDate { get; set; }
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
