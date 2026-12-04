namespace MoveVN.Application.Common.Security;

/// <summary>
/// Safe, authenticated references returned to clients instead of Cloudinary URLs or public ids.
/// The frontend must request these paths through the API client so the JWT is attached.
/// </summary>
public static class DocumentImageLink
{
    public const string VerificationPrefix = "/api/documents/verifications";
    public const string VehiclePrefix = "/api/documents/vehicles";

    public static string Verification(long verificationRequestId, string side)
        => $"{VerificationPrefix}/{verificationRequestId}/{side}";

    public static string Vehicle(long vehicleDocumentId)
        => $"{VehiclePrefix}/{vehicleDocumentId}";
}
