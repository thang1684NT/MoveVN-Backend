namespace MoveVN.Domain.Entities;

public class VehicleSurchargePolicy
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
    public decimal? LateGraceHours { get; set; }
    public decimal? LateDayThresholdHours { get; set; }
    public decimal? LateDailyRate { get; set; }
    public decimal? MaxAmount { get; set; }
    public bool IsActive { get; set; } = true;
    public DateTime CreatedAt { get; set; } = DateTime.UtcNow;
    public DateTime UpdatedAt { get; set; } = DateTime.UtcNow;

    public Vehicle Vehicle { get; set; } = null!;
}
