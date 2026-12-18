using MoveVN.Application.Modules.Bookings.DTOs;

namespace MoveVN.Application.Modules.Disputes.DTOs;

public class DisputeListRequest
{
    public string? ReportType { get; set; }
    public string? TrafficFineStatus { get; set; }
    public string? Status { get; set; }
    public string? Keyword { get; set; }
    public int Page { get; set; } = 1;
    public int PageSize { get; set; } = 10;
}

public class CreateDisputeRequest
{
    public CreateTrafficFineRequest? TrafficFine { get; set; }
    public List<string> EvidenceUploadTokens { get; set; } = [];
    public long BookingId { get; set; }
    public string ReportType { get; set; } = "Other";
    public string? PaymentScope { get; set; }
    public string Description { get; set; } = string.Empty;
    public string? EvidenceUrls { get; set; }
}

public class ResolveDisputeRequest
{
    public bool ContactAuthoritiesIfUnresolved { get; set; }
    public bool RequestAdminReview { get; set; }
    public bool AgreementFailed { get; set; }
    public decimal? CompensationTotalAmount { get; set; }
    public decimal? CustomerResponsibilityPercent { get; set; }
    public decimal? OwnerResponsibilityPercent { get; set; }
    public MoveVN.Application.Modules.Bookings.DTOs.CheckoutAdjustmentRequest? CheckoutAdjustment { get; set; }
    public string? PaymentAdjustmentNote { get; set; }
    public string Resolution { get; set; } = string.Empty;
    public string CompensationDirection { get; set; } = "NoCompensation";
    public string SettlementMethod { get; set; } = "ExternalOnly";
    public decimal? CompensationAmount { get; set; }
    public DateTime? UpdatedAt { get; set; }
}

public class RequestMoreEvidenceRequest
{
    public string RequestedFrom { get; set; } = string.Empty;
    public string Message { get; set; } = string.Empty;
    public DateTime? UpdatedAt { get; set; }
}

public class AddDisputeEvidenceRequest
{
    public List<string> EvidenceUploadTokens { get; set; } = [];
    public string? EvidenceUrls { get; set; }
    public string Message { get; set; } = string.Empty;
    public DateTime? UpdatedAt { get; set; }
}

public class ConfirmExternalSettlementRequest
{
    public DateTime? UpdatedAt { get; set; }
}

public class AdminCloseDisputeRequest
{
    public string Reason { get; set; } = string.Empty;
    public DateTime? UpdatedAt { get; set; }
}

public class DisputeListItem
{
    public bool ContactAuthoritiesIfUnresolved { get; set; }
    public decimal? CompensationTotalAmount { get; set; }
    public decimal? CustomerResponsibilityPercent { get; set; }
    public decimal? OwnerResponsibilityPercent { get; set; }
    public string? TrafficFineStatus { get; set; }
    public decimal? TrafficFineAmount { get; set; }
    public DateTime? TrafficFineDueAt { get; set; }
    public string? PaymentScope { get; set; }
    public string? PaymentAdjustmentNote { get; set; }
    public bool AdminManaged { get; set; }
    public bool CustomerAccepted { get; set; }
    public bool OwnerAccepted { get; set; }
    public DateTime? CustomerAcceptedAt { get; set; }
    public DateTime? OwnerAcceptedAt { get; set; }
    public long Id { get; set; }
    public long BookingId { get; set; }
    public string BookingCode { get; set; } = string.Empty;
    public string? VehicleName { get; set; }
    public string? VehicleLicensePlate { get; set; }
    public long OpenedBy { get; set; }
    public string OpenedByName { get; set; } = string.Empty;
    public long CustomerId { get; set; }
    public string CustomerName { get; set; } = string.Empty;
    public long OwnerId { get; set; }
    public string OwnerName { get; set; } = string.Empty;
    public long? AssignedStaffId { get; set; }
    public string? AssignedStaffName { get; set; }
    public string Status { get; set; } = string.Empty;
    public string ReportType { get; set; } = string.Empty;
    public string Description { get; set; } = string.Empty;
    public string? EvidenceUrls { get; set; }
    public string? Resolution { get; set; }
    public string CompensationDirection { get; set; } = string.Empty;
    public string SettlementMethod { get; set; } = string.Empty;
    public decimal? CompensationAmount { get; set; }
    public decimal? AdminApprovedAmount { get; set; }
    public decimal? FinalCompensationAmount { get; set; }
    public decimal PlatformSettledAmount { get; set; }
    public DateTime? PlatformSettlementCompletedAt { get; set; }
    public decimal ExternalSettlementAmount { get; set; }
    public bool CustomerExternalConfirmed { get; set; }
    public DateTime? CustomerExternalConfirmedAt { get; set; }
    public bool OwnerExternalConfirmed { get; set; }
    public DateTime? OwnerExternalConfirmedAt { get; set; }
    public long? DecidedBy { get; set; }
    public DateTime? DecisionIssuedAt { get; set; }
    public long? ClosedBy { get; set; }
    public DateTime? ClosedAt { get; set; }
    public string? AdminCloseReason { get; set; }
    public long? EscalatedBy { get; set; }
    public DateTime? EscalatedAt { get; set; }
    public string? EvidenceRequestedFrom { get; set; }
    public string? EvidenceRequestMessage { get; set; }
    public DateTime? EvidenceRequestedAt { get; set; }
    public DateTime? EvidenceRespondedAt { get; set; }
    public DateTime? ResolvedAt { get; set; }
    public DateTime CreatedAt { get; set; }
    public DateTime UpdatedAt { get; set; }
}

public class DisputeDetailResponse : DisputeListItem
{
    public DisputeOwnerPaymentResponse? OwnerPayment { get; set; }
    public DateTime? FollowUpDueAt { get; set; }
    public string? FollowUpStage { get; set; }
    public bool FollowUpOverdue { get; set; }
    public TrafficFineResponse? TrafficFine { get; set; }
    public string? CheckoutAdjustmentJson { get; set; }
    public DateTime? CheckoutAdjustmentAppliedAt { get; set; }
    public List<DisputeAuditLogItem> AuditLogs { get; set; } = [];
    public List<InspectionReportResponse> InspectionReports { get; set; } = [];
    public List<DisputeEvidenceSubmissionItem> EvidenceSubmissions { get; set; } = [];
}

public class DisputeOwnerPaymentResponse
{
    public string BankName { get; set; } = string.Empty;
    public string BankAccountNumber { get; set; } = string.Empty;
    public string BankAccountHolderName { get; set; } = string.Empty;
    public decimal Amount { get; set; }
    public string TransferContent { get; set; } = string.Empty;
    public string? QrCode { get; set; }
}

public class DisputeEvidenceSubmissionItem
{
    public long Id { get; set; }
    public long SubmittedBy { get; set; }
    public string SubmittedByName { get; set; } = string.Empty;
    public string SubmittedRole { get; set; } = string.Empty;
    public string Message { get; set; } = string.Empty;
    public string? EvidenceUrls { get; set; }
    public DateTime CreatedAt { get; set; }
}

public class DisputeAuditLogItem
{
    public long Id { get; set; }
    public long? ActorId { get; set; }
    public string? ActorRole { get; set; }
    public string ActorName { get; set; } = string.Empty;
    public string Action { get; set; } = string.Empty;
    public string? OldValue { get; set; }
    public string? NewValue { get; set; }
    public DateTime CreatedAt { get; set; }
}
