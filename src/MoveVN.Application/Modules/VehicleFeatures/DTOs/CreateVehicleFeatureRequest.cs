namespace MoveVN.Application.Modules.VehicleFeatures.DTOs;

public class CreateVehicleFeatureRequest
{
    public string Name { get; set; } = string.Empty;
    public string? NameEn { get; set; }
    public string VehicleType { get; set; } = string.Empty;
}
