using MongoDB.Bson;
using MongoDB.Bson.Serialization.Attributes;

namespace MoveVN.Domain.Documents;

public class DemandSnapshotDocument
{
    [BsonId]
    [BsonRepresentation(BsonType.ObjectId)]
    public string? Id { get; set; }
    public int AreaId { get; set; }
    public string VehicleType { get; set; } = string.Empty;
    public DateOnly RentalDate { get; set; }
    public int BookedVehicleCount { get; set; }
    public int TotalEligibleVehicleCount { get; set; }
    public decimal DemandRate { get; set; }
    public DateTime CalculatedAt { get; set; }
    public DateTime CreatedAt { get; set; } = DateTime.UtcNow;
}

