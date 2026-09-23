namespace MoveVN.Application.Modules.Vehicles.DTOs;

public sealed class VehicleDescriptionSuggestionRequest
{
    public int BrandId { get; set; }
    public int ModelId { get; set; }
    public int? VariantId { get; set; }
    public string VehicleType { get; set; } = string.Empty;
    public short Year { get; set; }
    public int? OdometerKm { get; set; }
    public string? Address { get; set; }
    public int? AreaId { get; set; }
    public List<int> FeatureIds { get; set; } = [];
    public string? ExistingDescription { get; set; }
}

public sealed class VehicleDescriptionSuggestionResponse
{
    public string Description { get; set; } = string.Empty;
}
