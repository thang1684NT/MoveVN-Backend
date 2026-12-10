namespace MoveVN.Domain.Entities;

public class CustomerDriverLicense
{
    public long Id { get; set; }
    public long UserId { get; set; }
    public string VehicleType { get; set; } = string.Empty;
    public string? LicenseNumber { get; set; }
    public string? LicenseClass { get; set; }
    /// <summary>Ngày cấp/trúng tuyển GPLX (từ OCR hoặc staff nhập) — dùng xét quyền cũ A1 tiền 2025.</summary>
    public DateOnly? LicenseIssueDate { get; set; }
    /// <summary>Ngày hết hạn GPLX (từ OCR hoặc staff nhập). Null khi không thời hạn hoặc chưa đọc được.</summary>
    public DateOnly? LicenseExpiryDate { get; set; }
    /// <summary>Trạng thái hạn GPLX từ OCR ("Unlimited" = không thời hạn = bằng cũ) — dùng xét quyền cũ A1.</summary>
    public string? LicenseExpiryStatus { get; set; }
    public string? FrontImageUrl { get; set; }
    public string? FrontImagePublicId { get; set; }
    public long VerificationRequestId { get; set; }
    public decimal? OcrConfidence { get; set; }
    public DateTime VerifiedAt { get; set; } = DateTime.UtcNow;
    public DateTime? LastSubmittedAt { get; set; }
    public DateTime CreatedAt { get; set; } = DateTime.UtcNow;
    public DateTime? UpdatedAt { get; set; }
}
