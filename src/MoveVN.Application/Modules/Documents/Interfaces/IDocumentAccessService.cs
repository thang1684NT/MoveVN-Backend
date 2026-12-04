namespace MoveVN.Application.Modules.Documents.Interfaces;

public interface IDocumentAccessService
{
    Task<DocumentImageContent> GetVerificationImageAsync(
        long verificationRequestId, string side, CancellationToken cancellationToken = default);

    Task<DocumentImageContent> GetVehicleDocumentImageAsync(
        long vehicleDocumentId, CancellationToken cancellationToken = default);
}
