namespace MoveVN.Application.Modules.Vehicles.DTOs;

public class VehicleSurchargePolicyRequest
{
    public long? Id { get; set; }
    public string FeeType { get; set; } = string.Empty;
    public string Name { get; set; } = string.Empty;
    public string? Description { get; set; }
    public string CalculationMethod { get; set; } = string.Empty;
    public decimal UnitPrice { get; set; }
    public int? IncludedKm { get; set; }
    public string? AllowanceScope { get; set; }
    public int? LateGraceMinutes { get; set; }
    public int? LateDayThresholdMinutes { get; set; }
    public decimal? LateDailyRate { get; set; }
    public decimal? MaxAmount { get; set; }
    public bool IsActive { get; set; } = true;
}

public class VehicleSurchargePolicyResponse
{
    public long Id { get; set; }
    public long VehicleId { get; set; }
    public string FeeType { get; set; } = string.Empty;
    public string Name { get; set; } = string.Empty;
    public string? Description { get; set; }
    public string CalculationMethod { get; set; } = string.Empty;
    public decimal UnitPrice { get; set; }
    public int? IncludedKm { get; set; }
    public string? AllowanceScope { get; set; }
    public int? LateGraceMinutes { get; set; }
    public int? LateDayThresholdMinutes { get; set; }
    public decimal? LateDailyRate { get; set; }
    public decimal? MaxAmount { get; set; }
    public bool IsActive { get; set; }
    public DateTime CreatedAt { get; set; }
    public DateTime UpdatedAt { get; set; }
}
