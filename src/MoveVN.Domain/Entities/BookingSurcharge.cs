namespace MoveVN.Domain.Entities;

public class BookingSurcharge
{
    public long Id { get; set; }
    public long BookingId { get; set; }
    public long BookingSurchargeTermId { get; set; }
    public string FeeType { get; set; } = string.Empty;
    public string Name { get; set; } = string.Empty;
    public string? Description { get; set; }
    public string CalculationMethod { get; set; } = string.Empty;
    public decimal UnitPrice { get; set; }
    public decimal Quantity { get; set; }
    public decimal Amount { get; set; }
    public decimal? MaxAmount { get; set; }
    public string Status { get; set; } = "Pending";
    public long? CreatedBy { get; set; }
    public DateTime CreatedAt { get; set; } = DateTime.UtcNow;
    public DateTime UpdatedAt { get; set; } = DateTime.UtcNow;
    public string? EvidenceNote { get; set; }
    public string? EvidenceImageUrlsJson { get; set; }

    public Booking Booking { get; set; } = null!;
    public BookingSurchargeTerm BookingSurchargeTerm { get; set; } = null!;
}
