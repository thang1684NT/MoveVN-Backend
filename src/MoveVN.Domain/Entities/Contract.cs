namespace MoveVN.Domain.Entities;

public static class ContractStatus
{
    public const string Draft = "Draft";
    public const string PendingSigning = "PendingSigning";
    public const string Overdue = "Overdue";
    public const string Active = "Active";
    public const string Completed = "Completed";
    public const string Cancelled = "Cancelled";
    public const string Terminated = "Terminated";
    public const string Superseded = "Superseded";
}

public static class ContractSignStatus
{
    public const string Unsigned = "Unsigned";
    public const string Signed = "Signed";
}

public class Contract
{
    public int Revision { get; set; } = 1;
    public long Id { get; set; }
    public long BookingId { get; set; }
    public string ContractNumber { get; set; } = string.Empty;
    public string Version { get; set; } = "1.0";
    public string VerificationCode { get; set; } = string.Empty;
    public string Status { get; set; } = "Draft";
    public DateTime? SentAt { get; set; }
    public long OwnerId { get; set; }
    public string OwnerSignStatus { get; set; } = "Unsigned";
    public DateTime? OwnerSignedAt { get; set; }
    public long CustomerId { get; set; }
    public string CustomerSignStatus { get; set; } = "Unsigned";
    public DateTime? CustomerSignedAt { get; set; }
    public string SignMethod { get; set; } = "OTP";
    public long? CreatedBy { get; set; }
    public string DataSnapshotJson { get; set; } = string.Empty;
    public string? OwnerSignedByIp { get; set; }
    public string? CustomerSignedByIp { get; set; }
    public long? CancelledBy { get; set; }
    public string? CancelReason { get; set; }
    public DateTime? CancelledAt { get; set; }
    public long? CompletedBy { get; set; }
    public DateTime? CompletedAt { get; set; }
    public DateTime CreatedAt { get; set; } = DateTime.UtcNow;
    public DateTime UpdatedAt { get; set; } = DateTime.UtcNow;
}
