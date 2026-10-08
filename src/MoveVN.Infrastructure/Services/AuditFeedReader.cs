using MongoDB.Bson;
using MongoDB.Driver;
using MoveVN.Domain.Documents;
using MoveVN.Infrastructure.Persistence.Mongo;

namespace MoveVN.Infrastructure.Services;

public sealed class AuditFeedReader(MongoDbContext mongo)
{
    public async Task<(List<AuditLogDocument> Items, int TotalCount)> GetPagedAsync(string? entityType, string? action,
        DateTime? from, DateTime? to, int page, int pageSize, CancellationToken ct)
    {
        var pipeline = BuildPipeline(entityType, action, from, to, page, pageSize);
        var result = await mongo.Database.GetCollection<BsonDocument>("audit_logs")
            .Aggregate<BsonDocument>(pipeline.ToArray(), new AggregateOptions { AllowDiskUse = true }).FirstOrDefaultAsync(ct);
        if (result is null) return ([], 0);
        var total = result["total"].AsBsonArray;
        var count = total.Count == 0 ? 0 : checked((int)total[0]["count"].ToInt64());
        var items = result["items"].AsBsonArray.Select(v => v.AsBsonDocument)
            .Select(d => Map(d, d["_feedType"].AsString, d["_feedSource"].AsString)).ToList();
        return (items, count);
    }
    internal static List<BsonDocument> BuildPipeline(string? entityType, string? action, DateTime? from, DateTime? to, int page, int pageSize)
    {
        page = Math.Max(1, page); pageSize = Math.Clamp(pageSize, 1, 100);
        var offset = ((long)page - 1) * pageSize;
        var pipeline = new List<BsonDocument>();
        foreach (var (collection, type, source) in new[] {
            ("audit_logs", "", "Business"), ("user_management_audit_logs", "User", "UserManagement"),
            ("contract_audit_logs", "Contract", "ContractHistory"), ("withdrawal_audit_logs", "WithdrawalRequest", "WithdrawalHistory") })
        {
            if (type.Length > 0 && !string.IsNullOrWhiteSpace(entityType) && entityType != type) continue;
            var stages = new List<BsonDocument> { new("$addFields", new BsonDocument {
                { "_feedType", type }, { "_feedSource", source },
                { "_sortId", new BsonDocument("$concat", new BsonArray { source + ":", new BsonDocument("$toString", "$_id") }) },
                { "_normalizedAction", source == "WithdrawalHistory"
                    ? new BsonDocument("$cond", new BsonArray { new BsonDocument("$regexMatch", new BsonDocument { { "input", "$Action" }, { "regex", "^Withdrawal\\." } }), "$Action", new BsonDocument("$concat", new BsonArray { "Withdrawal.", "$Action" }) }) : (BsonValue)"$Action" },
            }) };
            var filter = new BsonDocument();
            if (type.Length == 0 && !string.IsNullOrWhiteSpace(entityType)) filter.Add("EntityType", entityType);
            if (!string.IsNullOrWhiteSpace(action)) filter.Add("_normalizedAction", new BsonRegularExpression(action, "i"));
            if (from.HasValue || to.HasValue)
            {
                var bounds = new BsonDocument();
                if (from.HasValue) bounds.Add("$gte", Utc(from.Value));
                if (to.HasValue) bounds.Add("$lt", Utc(to.Value).AddDays(1));
                filter.Add("Timestamp", bounds);
            }
            if (filter.ElementCount > 0) stages.Add(new BsonDocument("$match", filter));
            if (collection == "audit_logs" && (string.IsNullOrWhiteSpace(entityType) || entityType == "Contract"))
                stages.AddRange(LegacyContractAuditConsolidation.Stages(filter.GetValue("Timestamp", null)));
            if (collection == "audit_logs") pipeline.AddRange(stages);
            else pipeline.Add(new BsonDocument("$unionWith", new BsonDocument { { "coll", collection }, { "pipeline", new BsonArray(stages) } }));
        }
        pipeline.Add(new BsonDocument("$sort", new BsonDocument { { "Timestamp", -1 }, { "_sortId", -1 } }));
        pipeline.Add(new BsonDocument("$facet", new BsonDocument {
            { "items", new BsonArray { new BsonDocument("$skip", offset), new BsonDocument("$limit", pageSize) } },
            { "total", new BsonArray { new BsonDocument("$count", "count") } },
        }));
        return pipeline;
    }
    internal static AuditLogDocument Map(BsonDocument d, string type, string source)
    {
        string? Text(string key) => d.TryGetValue(key, out var v) && !v.IsBsonNull ? v.ToString() : null;
        long? Number(string key) => d.TryGetValue(key, out var v) && !v.IsBsonNull ? v.ToInt64() : null;
        var action = Text("Action") ?? "";
        var entityId = Number(source switch { "UserManagement" => "TargetUserId", "ContractHistory" => "ContractId", "WithdrawalHistory" => "WithdrawalId", _ => "EntityId" });
        return new AuditLogDocument {
            Id = $"{source}:{Text("_id")}", Source = Text("Source") ?? source,
            ActorId = Number("ActorId"), ActorName = Text("ActorName"), ActorRole = Text("ActorRole") ?? "System",
            Action = source == "WithdrawalHistory" && !action.StartsWith("Withdrawal.") ? $"Withdrawal.{action}" : action,
            EntityType = type.Length == 0 ? Text("EntityType") ?? "" : type, EntityId = entityId,
            OldValue = Text("OldValue") ?? Text("OldStatus"),
            NewValue = Text("NewValue") ?? (Text("Note") is { Length: > 0 } note ? System.Text.Json.JsonSerializer.Serialize(new { Status = Text("NewStatus"), Note = note }) : Text("NewStatus")),
            Timestamp = d.TryGetValue("Timestamp", out var at) ? at.ToUniversalTime() : DateTime.UnixEpoch,
            IpAddress = Text("IpAddress"), UserAgent = Text("UserAgent"), CorrelationId = Text("CorrelationId"), Outcome = Text("Outcome"),
        };
    }
    private static DateTime Utc(DateTime value) => value.Kind == DateTimeKind.Unspecified ? new DateTimeOffset(value, TimeSpan.FromHours(7)).UtcDateTime : value.ToUniversalTime();
}
