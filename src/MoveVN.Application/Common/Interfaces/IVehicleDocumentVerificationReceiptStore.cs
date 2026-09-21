namespace MoveVN.Application.Common.Interfaces;

public interface IVehicleDocumentVerificationReceiptStore
{
    Task<string> CreateAsync(VehicleDocumentVerificationReceipt receipt, CancellationToken cancellationToken = default);
    Task<VehicleDocumentVerificationReceipt?> GetAsync(string verificationId, CancellationToken cancellationToken = default);
    Task<VehicleDocumentVerificationReceipt?> ConsumeAsync(string verificationId, CancellationToken cancellationToken = default);
}

public sealed class VehicleDocumentVerificationReceipt
{
    public long OwnerId { get; set; }
    public string FileHash { get; set; } = string.Empty;
    public string VehicleType { get; set; } = string.Empty;
    public int BrandId { get; set; }
    public int ModelId { get; set; }
    public string LicensePlate { get; set; } = string.Empty;
    public DateTime ExpiresAt { get; set; }
    public VehicleRegistrationVerificationResult Result { get; set; } = new();
}
