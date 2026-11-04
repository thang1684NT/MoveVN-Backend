namespace MoveVN.Application.Modules.Vehicles.DTOs;

public class UpdateVehicleRequest
{
    public short Year { get; set; }
    public string LicensePlate { get; set; } = string.Empty;
    public int? OdometerKm { get; set; }
    public string? Description { get; set; }
    public string? DescriptionEn { get; set; }
    public string Address { get; set; } = string.Empty;
    public int? AreaId { get; set; }
    public decimal? Latitude { get; set; }
    public decimal? Longitude { get; set; }
    public decimal? DeliveryFreeRadiusKm { get; set; }
    public decimal? DeliveryFeePerKm { get; set; }
    public decimal? DeliveryMaxRadiusKm { get; set; }
    public decimal PricePerDay { get; set; }
    public int DepositPercent { get; set; }
    public bool SecurityRequiresDeposit { get; set; }
    public decimal SecurityDepositAmount { get; set; }
    public List<int> FeatureIds { get; set; } = [];
    public List<string>? ImageUrls { get; set; }
    public int? FeaturedImageIndex { get; set; }
    public List<VehicleSurchargePolicyRequest> SurchargePolicies { get; set; } = [];
}
