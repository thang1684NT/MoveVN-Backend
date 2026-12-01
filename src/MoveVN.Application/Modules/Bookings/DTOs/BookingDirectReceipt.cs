namespace MoveVN.Application.Modules.Bookings.DTOs;

/// <summary>Detached data from the existing booking history; never mapped to a new table or wallet balance.</summary>
public class BookingDirectReceipt
{
    public long Id { get; set; }
    public long BookingId { get; set; }
    public long ConfirmedBy { get; set; }
    public decimal Amount { get; set; }
    public decimal TotalReceivedAfter { get; set; }
    public decimal ExpectedReceivedAmount { get; set; }
    public string Method { get; set; } = string.Empty;
    public string Note { get; set; } = string.Empty;
    public string IdempotencyKey { get; set; } = string.Empty;
    public DateTime CreatedAt { get; set; } = DateTime.UtcNow;
}
