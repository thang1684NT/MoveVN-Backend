using MoveVN.Domain.Entities;

namespace MoveVN.Application.Modules.Bookings.DTOs;

public class CreateInspectionReportRequest
{
    public DateTime? ActualReturnAt { get; set; }
    public int? OdometerKm { get; set; }
    public string? FuelLevel { get; set; }
    public bool DamageNoted { get; set; }
    public string? DamageDescription { get; set; }
    public IReadOnlyCollection<InspectionImageUpload> Images { get; set; } = [];
}

public class InspectionImageUpload
{
    public Stream Content { get; set; } = Stream.Null;
    public string FileName { get; set; } = string.Empty;
}

public class InspectionReportResponse
{
    public int Version { get; set; }
    public List<InspectionReportRevision> Revisions { get; set; } = [];
    public DateTime? ActualReturnAt { get; set; }
    public decimal? LateReturnFee { get; set; }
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
    public int ExpectedVersion { get; set; }
    public string Reason { get; set; } = string.Empty;
    public DateTime ActualReturnAt { get; set; }
    public int? OdometerKm { get; set; }
    public string? FuelLevel { get; set; }
    public bool DamageNoted { get; set; }
    public string? DamageDescription { get; set; }
}

public class ConfirmCheckoutRequest
{
    public int ExpectedVersion { get; set; } = 1;
}

public class CheckoutAdjustmentRequest
{
    public int ExpectedVersion { get; set; }
    [System.Text.Json.Serialization.JsonRequired]
    public decimal FinalLateReturnFee { get; set; }
    public DateTime? ActualReturnAt { get; set; }
}

public class CheckInOutImageResponse
{
    public long Id { get; set; }
    public long BookingId { get; set; }
    public long? InspectionId { get; set; }
    public string ImageUrl { get; set; } = string.Empty;
    public string ImageType { get; set; } = string.Empty;
    public long UploadedBy { get; set; }
    public DateTime CreatedAt { get; set; }
}
