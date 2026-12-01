namespace MoveVN.Application.Modules.Bookings.DTOs;

/// <summary>Detached surcharge history data; does not add a table or move wallet funds.</summary>
public class BookingSurchargeReceipt
{
    public long Id { get; set; }
    public long BookingId { get; set; }
    public string Type { get; set; } = "ExternalSurcharge";
    public decimal Amount { get; set; }
    public string SourceKey { get; set; } = string.Empty;
    public long? SurchargeTermId { get; set; }
    public string? FeeType { get; set; }
    public DateTime CreatedAt { get; set; } = DateTime.UtcNow;
}
