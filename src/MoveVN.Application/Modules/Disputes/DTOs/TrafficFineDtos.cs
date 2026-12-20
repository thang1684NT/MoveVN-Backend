namespace MoveVN.Application.Modules.Disputes.DTOs;

public class CreateTrafficFineRequest
{
    public string NoticeNumber { get; set; } = string.Empty;
    public string IssuingAuthority { get; set; } = string.Empty;
    public string LicensePlate { get; set; } = string.Empty;
    public DateTime ViolationAt { get; set; }
    public DateTime DueAt { get; set; }
    public decimal Amount { get; set; }
    public string PaymentMode { get; set; } = "CustomerPaysAuthority";
    public DateTime? OwnerPaidAt { get; set; }
    public string? OwnerPaymentEvidenceUrls { get; set; }
    public List<string> OwnerPaymentEvidenceTokens { get; set; } = [];
}

public class TrafficFineActionRequest
{
    public int ExpectedVersion { get; set; }
    public string Note { get; set; } = string.Empty;
    public bool? ContactAuthoritiesIfUnresolved { get; set; }
}
public class RespondTrafficFineRequest : TrafficFineActionRequest
{
    public bool AcceptResponsibility { get; set; }
}
public class RespondTrafficFineRejectionRequest : TrafficFineActionRequest
{
    public bool AcceptRejection { get; set; }
}
public class SubmitTrafficFinePaymentRequest : TrafficFineActionRequest
{
    public decimal Amount { get; set; }
    public DateTime PaidAt { get; set; }
    public string TransactionReference { get; set; } = string.Empty;
    public string EvidenceUrls { get; set; } = string.Empty;
    public List<string> EvidenceUploadTokens { get; set; } = [];
}
public class ReviewTrafficFinePaymentRequest : TrafficFineActionRequest
{
    public long ProofId { get; set; }
    public bool Accept { get; set; }
}

public class TrafficFineResponse
{
    public long Id { get; set; }
    public int Version { get; set; }
    public string NoticeNumber { get; set; } = string.Empty;
    public string IssuingAuthority { get; set; } = string.Empty;
    public string LicensePlate { get; set; } = string.Empty;
    public DateTime ViolationAt { get; set; }
    public DateTime DueAt { get; set; }
    public decimal Amount { get; set; }
    public string PaymentMode { get; set; } = string.Empty;
    public DateTime? OwnerPaidAt { get; set; }
    public string? OwnerPaymentEvidenceUrls { get; set; }
    public string Status { get; set; } = string.Empty;
    public bool IsOverdue { get; set; }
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
    public List<MoveVN.Domain.Entities.TrafficFinePaymentProof> PaymentProofs { get; set; } = [];
}
