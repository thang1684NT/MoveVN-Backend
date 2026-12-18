using MoveVN.Domain.Entities;

namespace MoveVN.Application.Modules.Bookings.DTOs;

public class CheckoutSurchargeSelection
{
    public long TermId { get; set; }
    public decimal Quantity { get; set; } = 1;
    public string? Note { get; set; }
}

public class CheckoutSurchargeResponse
{
    public long TermId { get; set; }
    public string Name { get; set; } = string.Empty;
    public decimal Quantity { get; set; }
    public decimal UnitPrice { get; set; }
    public decimal Amount { get; set; }
    public string? Note { get; set; }
}

public class CheckInReviewRequest
{
    public int ExpectedVersion { get; set; } = 1;
    public string Reason { get; set; } = string.Empty;
}

public class CreateInspectionReportRequest
{
    public int ExpectedVersion { get; set; } = 1;
    public List<CheckoutSurchargeSelection> AdditionalSurcharges { get; set; } = [];
    public DateTime? ActualReturnAt { get; set; }
    public int? OdometerKm { get; set; }
    public string? FuelLevel { get; set; }
    public bool DamageNoted { get; set; }
    public string? DamageDescription { get; set; }
    public IReadOnlyCollection<InspectionImageUpload> Images { get; set; } = [];
}

public class InspectionImageUpload
{
    public string? PhotoCategory { get; set; }
    public Stream Content { get; set; } = Stream.Null;
    public string FileName { get; set; } = string.Empty;
    /// <summary>
    /// Gio chup do client khai bao (ISO 8601, UTC). Bat buoc khi file khong con EXIF
    /// (vd anh da qua xu ly watermark); backend doi chieu voi gio he thong.
    /// </summary>
    public DateTime? CapturedAt { get; set; }
}

public sealed record CheckoutDisputeResponse(long Id, DateTime UpdatedAt, bool CanWithdraw);

public class InspectionReportResponse
{
    public bool RequiresRevision { get; set; }
    public string? RevisionReason { get; set; }
    public int Version { get; set; }
    public CheckoutDisputeResponse? ActiveDispute { get; set; }
    public List<InspectionReportResponse> PreviousCheckIns { get; set; } = [];
    public int? DisplayVersion { get; set; }
    public List<InspectionReportRevision> Revisions { get; set; } = [];
    public DateTime? ActualReturnAt { get; set; }
    public decimal? LateReturnFee { get; set; }
    public decimal LateReturnHours { get; set; }
    public string? LateReturnFeeStatus { get; set; }
    public string? LateReturnFeeNote { get; set; }
    public decimal? ProposedLateReturnFee { get; set; }
    public List<CheckoutSurchargeResponse> AdditionalSurcharges { get; set; } = [];
    public int? InitialOdometerKm { get; set; }
    public decimal ExcessMileageFee { get; set; }
    public decimal? TravelledKm { get; set; }
    public decimal? IncludedKm { get; set; }
    public decimal? ExcessKm { get; set; }
    public decimal PendingSurchargeAmount { get; set; }
    public decimal ExternalPendingSurchargeAmount { get; set; }
    public decimal ExternalPaidSurchargeAmount { get; set; }
    public decimal PaidSurchargeAmount { get; set; }
    public decimal OutstandingSurchargeAmount { get; set; }
    public long Id { get; set; }
    public long BookingId { get; set; }
    public string Type { get; set; } = string.Empty;
    public long CreatedByUserId { get; set; }
    public int? OdometerKm { get; set; }
    public string? FuelLevel { get; set; }
    public bool DamageNoted { get; set; }
    public string? DamageDescription { get; set; }
    public string? ReportPdfUrl { get; set; }
    public string? CustomerSignatureUrl { get; set; }
    public bool IsCustomerConfirmed { get; set; }
    public DateTime CreatedAt { get; set; }
    public List<CheckInOutImageResponse> Images { get; set; } = new();
}

public class AmendCheckoutRequest
{
    public List<CheckoutSurchargeSelection>? AdditionalSurcharges { get; set; }
    public bool ApplyCurrentLateReturnPolicy { get; set; }
    public int ExpectedVersion { get; set; }
    public string Reason { get; set; } = string.Empty;
    public DateTime ActualReturnAt { get; set; }
    public int? OdometerKm { get; set; }
    public string? FuelLevel { get; set; }
    public bool DamageNoted { get; set; }
    public string? DamageDescription { get; set; }
}

public class CheckoutPaymentRequest
{
    public string Action { get; set; } = string.Empty;
    public int ExpectedVersion { get; set; }
    public string? Note { get; set; }
}

public class ConfirmCheckoutRequest
{
    public string PaymentMethod { get; set; } = string.Empty;
    public int ExpectedVersion { get; set; } = 1;
}

public class CheckoutSurchargeAdjustment
{
    public long TermId { get; set; }
    public decimal FinalAmount { get; set; }
}

public class CheckoutAdjustmentRequest
{
    public decimal? FinalExcessMileageFee { get; set; }
    // Null preserves additional fees; an empty list also preserves them.
    public List<CheckoutSurchargeAdjustment>? AdditionalSurchargeAdjustments { get; set; }
    public bool RefundExternalPaymentsToWallet { get; set; }
    public int ExpectedVersion { get; set; }
    [System.Text.Json.Serialization.JsonRequired]
    public decimal FinalLateReturnFee { get; set; }
    public DateTime? ActualReturnAt { get; set; }
}

public class CheckInOutImageResponse
{
    public string? PhotoCategory { get; set; }
    public long Id { get; set; }
    public long BookingId { get; set; }
    public long? InspectionId { get; set; }
    public string ImageUrl { get; set; } = string.Empty;
    public string ImageType { get; set; } = string.Empty;
    public long UploadedBy { get; set; }
    public DateTime CreatedAt { get; set; }
}
