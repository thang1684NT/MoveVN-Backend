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
    public decimal? LateGraceHours { get; set; }
    public decimal? LateDayThresholdHours { get; set; }
    // Giữ lại để tương thích client cũ gửi phút -> backend tự quy đổi sang giờ.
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
    public decimal? LateGraceHours { get; set; }
    public decimal? LateDayThresholdHours { get; set; }
    // Giữ để client cũ vẫn đọc được (quy đổi từ giờ ra phút).
    public int? LateGraceMinutes { get; set; }
    public int? LateDayThresholdMinutes { get; set; }
    public decimal? LateDailyRate { get; set; }
    public decimal? MaxAmount { get; set; }
    public bool IsActive { get; set; }
    public DateTime CreatedAt { get; set; }
    public DateTime UpdatedAt { get; set; }
}
