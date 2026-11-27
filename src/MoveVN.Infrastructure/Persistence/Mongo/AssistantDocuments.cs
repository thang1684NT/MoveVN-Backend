using System.Linq.Expressions;
using System.Text.Json;
using MongoDB.Bson;
using MongoDB.Bson.Serialization;
using MongoDB.Bson.Serialization.Serializers;
using MongoDB.Driver;
using MoveVN.Domain.Entities;
using MoveVN.Infrastructure.Services.Assistant;

namespace MoveVN.Infrastructure.Persistence.Mongo;

public record AssistantReadOptions(int? Limit = null, int Skip = 0, string? SortField = null, bool Descending = false);

public record AssistantDocumentChange(string Collection, string Json);
public record AssistantConversationSnapshot(AssistantConversation Conversation, IReadOnlyList<AssistantMessage> Messages, AssistantBookingDraft? Draft);

public interface IAssistantDocuments
{
    Task<List<T>> ReadAsync<T>(Expression<Func<T, bool>> filter, CancellationToken ct, AssistantReadOptions? options = null) where T : class;
    async Task<int> CountAsync<T>(Expression<Func<T, bool>> filter, CancellationToken ct) where T : class => (await ReadAsync(filter, ct)).Count;
    Task ApplyAsync(long sequence, IReadOnlyList<AssistantDocumentChange> changes, CancellationToken ct);
    async Task<AssistantConversationSnapshot?> SnapshotAsync(Guid id, CancellationToken ct)
    {
        var conversation = (await ReadAsync<AssistantConversation>(x => x.Id == id, ct)).SingleOrDefault();
        if (conversation == null) return null;
        return new(conversation, await ReadAsync<AssistantMessage>(x => x.ConversationId == id, ct),
            (await ReadAsync<AssistantBookingDraft>(x => x.ConversationId == id, ct)).SingleOrDefault());
    }
}

public sealed class MongoAssistantDocuments(MongoDbContext context) : IAssistantDocuments
{
    private static readonly IReadOnlyDictionary<Type, string> Collections = new Dictionary<Type, string>
    {
        [typeof(AssistantConversation)] = "assistant_conversations",
        [typeof(AssistantMessage)] = "assistant_messages",
        [typeof(AssistantBookingDraft)] = "assistant_booking_drafts",
        [typeof(AssistantTrace)] = "assistant_traces",
        [typeof(AssistantCaseBacklog)] = "assistant_case_backlog"
        ,[typeof(AssistantMutationResult)] = "assistant_mutation_results"
        ,[typeof(AssistantAnswerCacheEntry)] = AssistantAnswerCache.CollectionName
    };

    static MongoAssistantDocuments()
    {
        foreach (var type in Collections.Keys)
            if (!BsonClassMap.IsClassMapRegistered(type))
            {
                var map = new BsonClassMap(type);
                map.AutoMap();
                map.SetIgnoreExtraElements(true);
                foreach (var member in map.DeclaredMemberMaps)
                {
                    if (member.MemberType == typeof(Guid)) member.SetSerializer(new GuidSerializer(GuidRepresentation.Standard));
                    if (member.MemberType == typeof(Guid?)) member.SetSerializer(new NullableSerializer<Guid>(new GuidSerializer(GuidRepresentation.Standard)));
                    if (member.MemberType == typeof(decimal?)) member.SetSerializer(new NullableSerializer<decimal>(new DecimalSerializer(BsonType.Decimal128)));
                    if (member.MemberType == typeof(string) && member.MemberName.EndsWith("Json", StringComparison.Ordinal)
                        && member.MemberName != nameof(AssistantMutationResult.ProtectedResultJson))
                        member.SetSerializer(new JsonDocumentStringSerializer());
                }
                BsonClassMap.RegisterClassMap(map);
            }
    }

#pragma warning disable CS0618
    public static MongoCollectionSettings CollectionSettings => new() { GuidRepresentation = GuidRepresentation.Standard };
#pragma warning restore CS0618
    public static string Collection(Type type) => Collections[type];
    public static Type DocumentType(string collection) => Collections.Single(x => x.Value == collection).Key;
    public static AssistantDocumentChange Change(object value) => new(Collection(value.GetType()), JsonSerializer.Serialize(value, value.GetType()));
    public static BsonDocument ToBson(AssistantDocumentChange change) =>
        JsonSerializer.Deserialize(change.Json, DocumentType(change.Collection))!.ToBsonDocument(DocumentType(change.Collection));

    public Task<List<T>> ReadAsync<T>(Expression<Func<T, bool>> filter, CancellationToken ct, AssistantReadOptions? options = null) where T : class
    {
        var query = context.Database.GetCollection<T>(Collection(typeof(T)), CollectionSettings).Find(filter);
        if (options?.SortField != null)
            query = query.Sort((options.Descending ? Builders<T>.Sort.Descending(options.SortField) : Builders<T>.Sort.Ascending(options.SortField)).Ascending("_id"));
        if (options?.Skip > 0) query = query.Skip(options.Skip);
        if (options?.Limit != null) query = query.Limit(options.Limit);
        return query.ToListAsync(ct);
    }
    public async Task<int> CountAsync<T>(Expression<Func<T, bool>> filter, CancellationToken ct) where T : class =>
        checked((int)await context.Database.GetCollection<T>(Collection(typeof(T)), CollectionSettings).CountDocumentsAsync(filter, cancellationToken: ct));

    public async Task ApplyAsync(long sequence, IReadOnlyList<AssistantDocumentChange> changes, CancellationToken ct)
    {
        using var session = await context.Database.Client.StartSessionAsync(cancellationToken: ct);
        await session.WithTransactionAsync(async (s, token) =>
        {
            foreach (var change in changes)
            {
                var document = ToBson(change);
                var collection = context.Database.GetCollection<BsonDocument>(change.Collection, CollectionSettings);
                var filter = Builders<BsonDocument>.Filter.Eq("_id", document["_id"]);
                var previous = await collection.Find(s, filter).FirstOrDefaultAsync(token);
                if (sequence > 0 && previous != null && previous.GetValue("_syncSequence", 0).ToInt64() >= sequence) continue;
                // sequence 0 is reserved for migration/test seeding, before live writes are enabled.
                // A compatible V2 writer must retain V3 metadata it does not understand.
                if (previous != null)
                {
                    using var raw = JsonDocument.Parse(change.Json);
                    var present = raw.RootElement.EnumerateObject().Select(x => x.Name).ToHashSet(StringComparer.OrdinalIgnoreCase);
                    foreach (var name in document.Names.ToArray())
                        if (name != "_id" && previous.Contains(name) && !present.Contains(name)) document.Remove(name);
                    if (previous.TryGetValue("StateJson", out var oldState) && oldState.IsBsonDocument
                        && document.TryGetValue("StateJson", out var newState) && newState.IsBsonDocument)
                    {
                        var state = oldState.DeepClone().AsBsonDocument;
                        state.Merge(newState.AsBsonDocument, overwriteExistingElements: true);
                        var legacyChanged = false;
                        if (oldState.AsBsonDocument.TryGetValue("activeFilters", out var oldFilters) && oldFilters.IsBsonDocument
                            && newState.AsBsonDocument.TryGetValue("activeFilters", out var newFilters) && newFilters.IsBsonDocument)
                        {
                            var oldEvidence = oldState.AsBsonDocument.GetValue("slotEvidence", new BsonDocument()).AsBsonDocument;
                            var incomingEvidence = newState.AsBsonDocument.GetValue("slotEvidence", new BsonDocument()).AsBsonDocument;
                            var evidence = state.GetValue("slotEvidence", new BsonDocument()).DeepClone().AsBsonDocument;
                            foreach (var key in oldFilters.AsBsonDocument.Names.Union(newFilters.AsBsonDocument.Names))
                            {
                                if (oldFilters.AsBsonDocument.GetValue(key, BsonNull.Value).Equals(newFilters.AsBsonDocument.GetValue(key, BsonNull.Value))) continue;
                                if (incomingEvidence.TryGetValue(key, out var proof) && !proof.Equals(oldEvidence.GetValue(key, BsonNull.Value))) continue;
                                legacyChanged = true;
                                if (!newFilters.AsBsonDocument.Contains(key)) evidence.Remove(key);
                                else evidence[key] = new BsonDocument {
                                    ["origin"] = "legacy_unknown", ["confirmation"] = "Unconfirmed", ["sourceMessageId"] = BsonNull.Value,
                                    ["sourceTurnSequence"] = BsonNull.Value, ["evidenceText"] = BsonNull.Value,
                                    ["updatedAt"] = DateTime.UtcNow.ToString("O") };
                            }
                            state["slotEvidence"] = evidence;
                        }
                        if (legacyChanged)
                        {
                            state["focusVehicleId"] = BsonNull.Value; state["shownVehicles"] = new BsonArray();
                            var conversationId = document["_id"].AsBsonBinaryData.ToGuid(GuidRepresentation.Standard);
                            await context.Database.GetCollection<AssistantBookingDraft>(Collection(typeof(AssistantBookingDraft)), CollectionSettings)
                                .UpdateManyAsync(s, x => x.ConversationId == conversationId && x.BookingId == null && x.Status == "AwaitingConfirm",
                                    Builders<AssistantBookingDraft>.Update.Set(x => x.QuoteJson, null).Set(x => x.PreviousTotal, null)
                                        .Set(x => x.Status, "Collecting").Set("_syncSequence", sequence).Inc(x => x.Version, 1), cancellationToken: token);
                        }
                        document["StateJson"] = state;
                    }
                    var merged = previous.DeepClone().AsBsonDocument;
                    merged.Merge(document, overwriteExistingElements: true);
                    document = merged;
                }
                document["_syncSequence"] = sequence;
                await collection.ReplaceOneAsync(s, filter, document, new ReplaceOptions { IsUpsert = true }, token);
            }
            if (sequence > 0)
            {
                foreach (var change in changes)
                {
                    using var json = JsonDocument.Parse(change.Json);
                    var isConversation = change.Collection == Collection(typeof(AssistantConversation));
                    if (!json.RootElement.TryGetProperty(isConversation ? "Id" : "ConversationId", out var id)) continue;
                    await context.Database.GetCollection<AssistantConversation>(Collection(typeof(AssistantConversation)), CollectionSettings)
                        .UpdateOneAsync(s, x => x.Id == id.GetGuid(), Builders<AssistantConversation>.Update.Max(x => x.AppliedThroughSequence, sequence), cancellationToken: token);
                }
            }
            return true;
        }, new TransactionOptions(readConcern: ReadConcern.Snapshot, writeConcern: WriteConcern.WMajority), ct);
    }

    public async Task<AssistantConversationSnapshot?> SnapshotAsync(Guid id, CancellationToken ct)
    {
        // The advisory lock serializes writers per conversation and each batch is applied in a
        // single Mongo transaction, so the three collections are mutually consistent. A plain
        // primary read avoids a Mongo session/transaction round-trip on the hot read path; any
        // lag is guarded by the AppliedThroughSequence/StateVersion checks upstream.
        var conversations = context.Database.GetCollection<AssistantConversation>(Collection(typeof(AssistantConversation)), CollectionSettings);
        var conversation = await conversations.Find(x => x.Id == id).SingleOrDefaultAsync(ct);
        if (conversation == null) return null;
        var messages = await context.Database.GetCollection<AssistantMessage>(Collection(typeof(AssistantMessage)), CollectionSettings)
            .Find(x => x.ConversationId == id).SortByDescending(x => x.CreatedAt).ThenByDescending(x => x.TurnSequence).ThenByDescending(x => x.Id).Limit(50).ToListAsync(ct);
        var draft = await context.Database.GetCollection<AssistantBookingDraft>(Collection(typeof(AssistantBookingDraft)), CollectionSettings)
            .Find(x => x.ConversationId == id).SingleOrDefaultAsync(ct);
        return new AssistantConversationSnapshot(conversation, messages, draft);
    }

    public async Task EnsureReadyAsync(CancellationToken ct)
    {
        var hello = await context.Database.RunCommandAsync<BsonDocument>(new BsonDocument("hello", 1), cancellationToken: ct);
        if (!hello.Contains("setName") && hello.GetValue("msg", "") != "isdbgrid")
            throw new InvalidOperationException("Assistant requires MongoDB Atlas or a replica set with transactions.");
        using var session = await context.Database.Client.StartSessionAsync(cancellationToken: ct);
        session.StartTransaction(new TransactionOptions(readConcern: ReadConcern.Snapshot));
        try
        {
            // An empty transaction never contacts MongoDB. Perform a real read in a transaction.
            await context.Database.GetCollection<BsonDocument>(Collection(typeof(AssistantConversation)), CollectionSettings)
                .Find(session, FilterDefinition<BsonDocument>.Empty).Limit(1).FirstOrDefaultAsync(ct);
        }
        finally { await session.AbortTransactionAsync(ct); }
    }

    public async Task EnsureIndexesAsync(CancellationToken ct)
    {
        async Task Index<T>(IndexKeysDefinition<T> keys, bool unique = false, FilterDefinition<T>? partial = null) where T : class =>
            await context.Database.GetCollection<T>(Collection(typeof(T)), CollectionSettings).Indexes.CreateOneAsync(
                new CreateIndexModel<T>(keys, new CreateIndexOptions<T> { Unique = unique, PartialFilterExpression = partial }), cancellationToken: ct);
        await Index(Builders<AssistantConversation>.IndexKeys.Ascending(x => x.UserId).Descending(x => x.CreatedAt));
        await Index(Builders<AssistantConversation>.IndexKeys.Ascending(x => x.TicketId), true,
            Builders<AssistantConversation>.Filter.Type(x => x.TicketId, BsonType.Int64));
        await Index(Builders<AssistantMessage>.IndexKeys.Ascending(x => x.ConversationId).Ascending(x => x.ClientMessageId), true);
        await Index(Builders<AssistantMessage>.IndexKeys.Ascending(x => x.ConversationId).Ascending(x => x.CreatedAt));
        await Index(Builders<AssistantMessage>.IndexKeys.Ascending(x => x.Status).Ascending(x => x.LeaseUntil));
        await Index(Builders<AssistantBookingDraft>.IndexKeys.Ascending(x => x.ConversationId), true);
        await Index(Builders<AssistantBookingDraft>.IndexKeys.Ascending(x => x.UserId).Ascending(x => x.CreatedAt));
        await Index(Builders<AssistantTrace>.IndexKeys.Ascending(x => x.ConversationId).Ascending(x => x.MessageId).Ascending(x => x.Step));
        await Index(Builders<AssistantCaseBacklog>.IndexKeys.Ascending(x => x.ConversationId).Ascending(x => x.MessageId).Ascending(x => x.Reason), true);
        await Index(Builders<AssistantAnswerCacheEntry>.IndexKeys.Ascending(x => x.Key), true);
        await context.Database.GetCollection<AssistantAnswerCacheEntry>(AssistantAnswerCache.CollectionName, CollectionSettings).Indexes.CreateOneAsync(
            new CreateIndexModel<AssistantAnswerCacheEntry>(Builders<AssistantAnswerCacheEntry>.IndexKeys.Ascending(x => x.CreatedAt),
                new CreateIndexOptions<AssistantAnswerCacheEntry> { ExpireAfter = TimeSpan.FromHours(24) }), cancellationToken: ct);
    }
}

// Keep the existing service/API JSON contract, while persisting structured BSON.
public sealed class JsonDocumentStringSerializer : SerializerBase<string>
{
    public override string Deserialize(BsonDeserializationContext context, BsonDeserializationArgs args)
    {
        if (context.Reader.GetCurrentBsonType() == BsonType.Null) { context.Reader.ReadNull(); return null!; }
        using var stream = new MemoryStream();
        using (var writer = new Utf8JsonWriter(stream)) WriteJson(writer, BsonValueSerializer.Instance.Deserialize(context));
        return System.Text.Encoding.UTF8.GetString(stream.ToArray());
    }
    public override void Serialize(BsonSerializationContext context, BsonSerializationArgs args, string value)
    {
        if (value == null) { context.Writer.WriteNull(); return; }
        using var json = JsonDocument.Parse(value);
        BsonValueSerializer.Instance.Serialize(context, Convert(json.RootElement));
    }
    private static BsonValue Convert(JsonElement value) => value.ValueKind switch
    {
        JsonValueKind.Object => new BsonDocument(value.EnumerateObject().Select(p => new BsonElement(p.Name, Convert(p.Value)))),
        JsonValueKind.Array => new BsonArray(value.EnumerateArray().Select(Convert)),
        JsonValueKind.Number => value.TryGetInt64(out var number) ? new BsonInt64(number) : new BsonDecimal128(value.GetDecimal()),
        JsonValueKind.String => new BsonString(value.GetString()),
        JsonValueKind.True => BsonBoolean.True,
        JsonValueKind.False => BsonBoolean.False,
        _ => BsonNull.Value
    };
    private static void WriteJson(Utf8JsonWriter writer, BsonValue value)
    {
        switch (value.BsonType)
        {
            case BsonType.Document:
                writer.WriteStartObject();
                foreach (var element in value.AsBsonDocument) { writer.WritePropertyName(element.Name); WriteJson(writer, element.Value); }
                writer.WriteEndObject(); break;
            case BsonType.Array:
                writer.WriteStartArray(); foreach (var element in value.AsBsonArray) WriteJson(writer, element); writer.WriteEndArray(); break;
            case BsonType.Decimal128: writer.WriteNumberValue(Decimal128.ToDecimal(value.AsDecimal128)); break;
            case BsonType.Int64: writer.WriteNumberValue(value.AsInt64); break;
            case BsonType.Int32: writer.WriteNumberValue(value.AsInt32); break;
            case BsonType.Double: writer.WriteNumberValue(value.AsDouble); break;
            case BsonType.Boolean: writer.WriteBooleanValue(value.AsBoolean); break;
            case BsonType.String: writer.WriteStringValue(value.AsString); break;
            case BsonType.Null: writer.WriteNullValue(); break;
            default: throw new FormatException($"Unsupported assistant JSON BSON type: {value.BsonType}");
        }
    }
}
