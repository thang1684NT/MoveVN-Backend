using MongoDB.Bson;
using MongoDB.Bson.Serialization.Attributes;

namespace MoveVN.Domain.Documents;

// One user per Vietnam calendar day. This keeps counts after detailed auth logs expire.
public sealed class UserDailyActivityDocument
{
    [BsonId]
    [BsonRepresentation(BsonType.ObjectId)]
    public string? Id { get; set; }
    public long UserId { get; set; }
    public string Day { get; set; } = string.Empty;
}

public sealed class UserDailyActivityCoverageDocument
{
    [BsonId]
    public string Id { get; set; } = "auth-v1";
    public string FromDay { get; set; } = string.Empty;
    public DateTime CompletedAt { get; set; }
}
