namespace MoveVN.Domain.Entities;

public class TrafficFineCase
{
    public long Id { get; set; }
    public long DisputeId { get; set; }
    public int Version { get; set; } = 1;
    public string NoticeKey { get; set; } = string.Empty;
    public string NoticeNumber { get; set; } = string.Empty;
    public string IssuingAuthority { get; set; } = string.Empty;
    public string LicensePlate { get; set; } = string.Empty;
    public DateTime ViolationAt { get; set; }
    public DateTime DueAt { get; set; }
    public decimal Amount { get; set; }
    public string PaymentMode { get; set; } = "CustomerPaysAuthority";
    public DateTime? OwnerPaidAt { get; set; }
    public string? OwnerPaymentEvidenceUrls { get; set; }
    public string Status { get; set; } = "Submitted";
    public DateTime RentalStartAt { get; set; }
    public DateTime RentalEndAt { get; set; }
    public bool HasConfirmedRentalTimes { get; set; }
    public bool MatchesRentalPeriod { get; set; }
    public long? VerifiedBy { get; set; }
    public DateTime? VerifiedAt { get; set; }
    public string? VerificationNote { get; set; }
    public DateTime? CustomerRespondedAt { get; set; }
    public string? CustomerResponse { get; set; }
    public string? RejectionReason { get; set; }
    public DateTime? ResolvedAt { get; set; }
    public DateTime CreatedAt { get; set; } = DateTime.UtcNow;
    public DateTime UpdatedAt { get; set; } = DateTime.UtcNow;
    public List<TrafficFinePaymentProof> PaymentProofs { get; set; } = [];
}

public class TrafficFinePaymentProof
{
    public DateTime? OwnerReceiptConfirmedAt { get; set; }
    public long Id { get; set; }
    public long TrafficFineCaseId { get; set; }
    public long SubmittedBy { get; set; }
    public decimal Amount { get; set; }
    public DateTime PaidAt { get; set; }
    public string EvidenceUrls { get; set; } = string.Empty;
    public string TransactionReference { get; set; } = string.Empty;
    public string Note { get; set; } = string.Empty;
    public string Status { get; set; } = "Pending";
    public long? ReviewedBy { get; set; }
    public DateTime? ReviewedAt { get; set; }
    public string? ReviewNote { get; set; }
    public DateTime CreatedAt { get; set; } = DateTime.UtcNow;
}
