using MongoDB.Bson;
using MongoDB.Bson.Serialization.Attributes;

namespace MoveVN.Domain.Documents;

public class PricingCalculationLogDocument
{
    [BsonId]
    [BsonRepresentation(BsonType.ObjectId)]
    public string? Id { get; set; }
    public string QuoteId { get; set; } = string.Empty;
    public long? BookingId { get; set; }
    public long VehicleId { get; set; }
    public int AreaId { get; set; }
    public string VehicleType { get; set; } = string.Empty;
    public DateOnly RentalDate { get; set; }
    public BsonDocument Input { get; set; } = [];
    public BsonDocument Output { get; set; } = [];
    public DateTime CreatedAt { get; set; } = DateTime.UtcNow;
}

