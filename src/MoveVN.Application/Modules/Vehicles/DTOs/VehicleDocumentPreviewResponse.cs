namespace MoveVN.Application.Modules.Vehicles.DTOs;

public class VehicleDocumentPreviewResponse
{
    public string Recommendation { get; set; } = string.Empty;
    public string? Message { get; set; }
    public List<string> Flags { get; set; } = [];
    public string? VerificationId { get; set; }
    public DateTime? ExpiresAt { get; set; }
}
