namespace MoveVN.Domain.Entities;

public class ExtensionRequest
{
    public long Id { get; set; }
    public long BookingId { get; set; }
    public long ContractId { get; set; }
    public long CustomerId { get; set; }
    public int AdditionalDays { get; set; }
    public string? Note { get; set; }
    public string Status { get; set; } = "Pending";
    public long? RespondedBy { get; set; }
    public string? RejectReason { get; set; }
    public DateTime CreatedAt { get; set; } = DateTime.UtcNow;
    public DateTime? RespondedAt { get; set; }
}
