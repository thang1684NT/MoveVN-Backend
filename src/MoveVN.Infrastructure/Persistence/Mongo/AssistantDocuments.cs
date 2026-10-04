using System.Linq.Expressions;
using System.Text.Json;
using MongoDB.Bson;
using MongoDB.Bson.Serialization;
using MongoDB.Bson.Serialization.Serializers;
using MongoDB.Driver;
using MoveVN.Domain.Entities;

namespace MoveVN.Infrastructure.Persistence.Mongo;

public record AssistantReadOptions(int? Limit = null, int Skip = 0, string? SortField = null, bool Descending = false);

public record AssistantDocumentChange(string Collection, string Json);

public interface IAssistantDocuments
{
    Task<List<T>> ReadAsync<T>(Expression<Func<T, bool>> filter, CancellationToken ct, AssistantReadOptions? options = null) where T : class;
    async Task<int> CountAsync<T>(Expression<Func<T, bool>> filter, CancellationToken ct) where T : class => (await ReadAsync(filter, ct)).Count;
    Task ApplyAsync(long sequence, IReadOnlyList<AssistantDocumentChange> changes, CancellationToken ct);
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
                    if (member.MemberType == typeof(string) && member.MemberName.EndsWith("Json", StringComparison.Ordinal))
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
                document["_syncSequence"] = sequence;
                await collection.ReplaceOneAsync(s, filter, document, new ReplaceOptions { IsUpsert = true }, token);
            }
            return true;
        }, new TransactionOptions(readConcern: ReadConcern.Snapshot, writeConcern: WriteConcern.WMajority), ct);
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
