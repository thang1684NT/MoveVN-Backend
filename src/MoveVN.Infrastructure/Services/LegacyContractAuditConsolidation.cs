using MongoDB.Bson;

namespace MoveVN.Infrastructure.Services;

/// <summary>Hide only unambiguous pairs produced by the former dual contract audit writer.
/// Original documents remain untouched. Ambiguous or information-bearing summaries remain visible.</summary>
internal static class LegacyContractAuditConsolidation
{
    internal static IEnumerable<BsonDocument> Stages(BsonValue? timestampBounds)
    {
        var match = new BsonDocument("$expr", Pair("$$core", "$$ROOT"));
        // Do not hide a summary if its detailed counterpart is outside the selected dates.
        if (timestampBounds is not null) match.Add("Timestamp", timestampBounds.DeepClone());
        yield return new BsonDocument("$lookup", new BsonDocument {
            { "from", "contract_audit_logs" }, { "let", new BsonDocument("core", "$$ROOT") },
            { "pipeline", new BsonArray {
                new BsonDocument("$match", match), new BsonDocument("$limit", 2),
                new BsonDocument("$lookup", new BsonDocument {
                    { "from", "audit_logs" }, { "let", new BsonDocument("history", "$$ROOT") },
                    { "pipeline", new BsonArray {
                        new BsonDocument("$match", new BsonDocument("$expr", Pair("$$ROOT", "$$history"))),
                        new BsonDocument("$limit", 2), new BsonDocument("$project", new BsonDocument("_id", 1)),
                    } }, { "as", "_summaryCandidates" },
                }),
                new BsonDocument("$project", new BsonDocument("_unambiguous", Eq(Size("$_summaryCandidates"), 1))),
            } }, { "as", "_legacyContractPair" },
        });
        yield return new BsonDocument("$match", new BsonDocument("$expr", new BsonDocument("$not", new BsonArray {
            new BsonDocument("$and", new BsonArray {
                Eq(Size("$_legacyContractPair"), 1),
                Eq(new BsonDocument("$arrayElemAt", new BsonArray { "$_legacyContractPair._unambiguous", 0 }), true),
            }),
        })));
        yield return new BsonDocument("$unset", "_legacyContractPair");
    }

    private static BsonDocument Pair(string core, string history)
    {
        BsonValue Field(string document, string field) => document + "." + field;
        BsonValue Null(string document, string field) => new BsonDocument("$ifNull", new BsonArray { Field(document, field), BsonNull.Value });
        BsonValue Status(string document, string field) => new BsonDocument("$ifNull", new BsonArray { Field(document, field), "null" });
        var newStatus = new BsonDocument("$cond", new BsonArray {
            Eq(Null(history, "NewStatus"), BsonNull.Value), "null",
            new BsonDocument("$concat", new BsonArray { "\"", Field(history, "NewStatus"), "\"" }),
        });
        return new BsonDocument("$and", new BsonArray {
            Eq(Field(core, "EntityType"), "Contract"), Eq(Null(core, "Source"), BsonNull.Value),
            Eq(Null(core, "CorrelationId"), BsonNull.Value), Eq(Null(core, "Outcome"), BsonNull.Value),
            // Preserve summaries with independent actor snapshots or request metadata.
            Eq(Null(core, "ActorName"), BsonNull.Value), Eq(Null(core, "IpAddress"), BsonNull.Value), Eq(Null(core, "UserAgent"), BsonNull.Value),
            new BsonDocument("$gt", new BsonArray { Field(core, "EntityId"), 0 }),
            Eq(Field(core, "EntityId"), Field(history, "ContractId")),
            Eq(Field(core, "Action"), Field(history, "Action")),
            Eq(Null(core, "ActorId"), Null(history, "ActorId")), Eq(Null(core, "ActorRole"), Null(history, "ActorRole")),
            Eq(Status(core, "OldValue"), Status(history, "OldStatus")),
            Eq(Field(core, "NewValue"), new BsonDocument("$concat", new BsonArray { "{\"Status\":", newStatus, "}" })),
            // The old writer saved detailed history first, then the summary in the same request.
            new BsonDocument("$gte", new BsonArray { Field(core, "Timestamp"), Field(history, "Timestamp") }),
            new BsonDocument("$lte", new BsonArray { Field(core, "Timestamp"), new BsonDocument("$add", new BsonArray { Field(history, "Timestamp"), 1000 }) }),
        });
    }

    private static BsonDocument Eq(BsonValue left, BsonValue right) => new("$eq", new BsonArray { left, right });
    private static BsonDocument Size(BsonValue value) => new("$size", value);
}
