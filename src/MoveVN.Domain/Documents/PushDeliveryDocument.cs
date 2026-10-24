using MongoDB.Bson.Serialization.Attributes;

namespace MoveVN.Domain.Documents;

public sealed class PushDeliveryDocument
{
    [BsonId] public string Id { get; set; } = "";
    public long NotificationId { get; set; }
    public string UserId { get; set; } = "";
    public string Token { get; set; } = "";
    public string Status { get; set; } = "pending";
    public int Attempts { get; set; }
    public string? ReceiptId { get; set; }
    public DateTime NextAttemptAt { get; set; } = DateTime.UtcNow;
    public DateTime? LeaseUntil { get; set; }
    public DateTime ExpiresAt { get; set; } = DateTime.UtcNow.AddDays(7);
    public string? Error { get; set; }
}
