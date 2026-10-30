namespace MoveVN.Domain.Entities;

public static class AvailabilityAlertStatus
{
    public const string Active = "Active";
    public const string Notified = "Notified";
    public const string Cancelled = "Cancelled";
    public const string Expired = "Expired";
    public const string Booked = "Booked";
}

public class VehicleAvailabilityAlert
{
    public long Id { get; set; }
    public long UserId { get; set; }
    public long VehicleId { get; set; }
    public DateTime StartDate { get; set; }
    public DateTime EndDate { get; set; }
    public string Status { get; set; } = AvailabilityAlertStatus.Active;
    public DateTime CreatedAt { get; set; } = DateTime.UtcNow;
    public DateTime? ClosedAt { get; set; }
    public Vehicle Vehicle { get; set; } = null!;
}
