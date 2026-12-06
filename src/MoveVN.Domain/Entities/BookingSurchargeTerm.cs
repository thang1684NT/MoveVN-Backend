namespace MoveVN.Domain.Entities;

public class BookingSurchargeTerm
{
    public long Id { get; set; }
    public long BookingId { get; set; }
    public long VehicleId { get; set; }
    public long? VehicleSurchargePolicyId { get; set; }
    public string? PolicySource { get; set; }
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
    public DateTime CreatedAt { get; set; } = DateTime.UtcNow;

    public Booking Booking { get; set; } = null!;
    public Vehicle Vehicle { get; set; } = null!;
    public VehicleSurchargePolicy? VehicleSurchargePolicy { get; set; }
}
