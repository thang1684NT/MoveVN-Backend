using System.Globalization;
using MongoDB.Bson;
using MongoDB.Driver;
using MoveVN.Domain.Entities;
using MoveVN.Infrastructure.Persistence;
using Npgsql;

namespace DocumentProtection;

public sealed class RecordStores(Options options) : IAsyncDisposable
{
    public readonly NpgsqlConnection Postgres = new(options.Postgres);
    private readonly IMongoDatabase _mongo = new MongoClient(options.Mongo).GetDatabase(options.MongoDatabase);
    private static readonly string[] Collections = ["driver_license_verification_logs", "national_id_verification_logs", "vehicle_verification_logs"];

    // This migration is deliberately limited to identity, driver-licence and vehicle-registration
    // documents plus their verification metadata. Banking, contracts and date of birth are not
    // in scope and are left untouched by the scanner.
    internal static readonly (string Table, string[] Fields)[] PostgresScopes =
    [
        ("VerificationRequests", SensitiveFieldMapping.Fields[typeof(VerificationRequest)]),
        ("CustomerDriverLicenses", SensitiveFieldMapping.Fields[typeof(CustomerDriverLicense)]),
        ("VehicleDocuments", SensitiveFieldMapping.Fields[typeof(VehicleDocument)]),
        ("CustomerProfiles", ["NationalId", "VerifiedFullName", "Address"])
    ];

    internal static readonly string[] MongoFields = ["FilePublicId", "Request", "Response", "Message", "ErrorMessage", "DeletionReason"];
    private static string Quote(string s) => '"' + s.Replace("\"", "\"\"") + '"';
    private static string Column(string name) => Quote(string.Concat(name.Select((c, i) => char.IsUpper(c) ? (i > 0 ? "_" : "") + char.ToLowerInvariant(c) : c.ToString())));
    private static string Cast(string field) => field == "ExternalResultJson" ? "jsonb" : "text";

    public async Task OpenAsync(CancellationToken ct)
    {
        await Postgres.OpenAsync(ct);
        await using var command = new NpgsqlCommand("SELECT pg_try_advisory_lock(712466923)", Postgres);
        if (!(bool)(await command.ExecuteScalarAsync(ct))!) throw new InvalidOperationException("Another migration is running.");
        await _mongo.RunCommandAsync<BsonDocument>(new BsonDocument("ping", 1), cancellationToken: ct);
    }

    public async IAsyncEnumerable<StoredRecord> ScanAsync([System.Runtime.CompilerServices.EnumeratorCancellation] CancellationToken ct)
    {
        foreach (var (table, scope) in PostgresScopes)
        {
            var fields = scope.ToList();
            long cursor = 0;
            while (true)
            {
                var query = $"SELECT \"id\", {string.Join(",", fields.Select(f => Column(f) + "::text"))} FROM {Quote(table)} WHERE \"id\">@cursor ORDER BY \"id\" LIMIT @batch";
                await using var command = new NpgsqlCommand(query, Postgres);
                command.Parameters.AddWithValue("cursor", cursor); command.Parameters.AddWithValue("batch", options.BatchSize);
                var page = new List<StoredRecord>();
                await using (var reader = await command.ExecuteReaderAsync(ct))
                {
                    while (await reader.ReadAsync(ct))
                    {
                        cursor = reader.GetInt64(0);
                        var values = fields.Select((f, i) => (f, v: reader.IsDBNull(i + 1) ? null : reader.GetString(i + 1))).ToDictionary(x => x.f, x => x.v);
                        page.Add(new("postgres", table, cursor.ToString(CultureInfo.InvariantCulture), values));
                    }
                }
                foreach (var record in page) yield return record;
                if (page.Count < options.BatchSize) break;
            }
        }
        foreach (var name in Collections)
        {
            var collection = _mongo.GetCollection<BsonDocument>(name);
            var projection = new BsonDocument(MongoFields.Select(f => new BsonElement(f, 1))) { ["_id"] = 1 };
            using var cursor = await collection.FindAsync(FilterDefinition<BsonDocument>.Empty,
                new FindOptions<BsonDocument> { BatchSize = options.BatchSize, Projection = projection }, ct);
            while (await cursor.MoveNextAsync(ct))
            foreach (var row in cursor.Current)
            {
                var values = row.Elements.Where(e => e.Name != "_id").ToDictionary(e => e.Name, e => (string?)e.Value.ToJson());
                yield return new("mongo", name, row["_id"].ToJson(), values);
            }
        }
    }

    public async Task<bool> CompareExchangeAsync(StoredRecord before, StoredRecord after, CancellationToken ct)
    {
        if (before.Store == "mongo")
        {
            var filters = new List<FilterDefinition<BsonDocument>> { Builders<BsonDocument>.Filter.Eq("_id", ParseValue(before.Id)) };
            foreach (var field in MongoFields)
                filters.Add(before.Values.TryGetValue(field, out var v)
                    ? Builders<BsonDocument>.Filter.Eq(field, ParseValue(v!)) : Builders<BsonDocument>.Filter.Exists(field, false));
            var updates = after.Values.Select(p => Builders<BsonDocument>.Update.Set(p.Key, ParseValue(p.Value!))).ToArray();
            if (updates.Length == 0) return true;
            var result = await _mongo.GetCollection<BsonDocument>(before.Table).UpdateOneAsync(
                Builders<BsonDocument>.Filter.And(filters), Builders<BsonDocument>.Update.Combine(updates), cancellationToken: ct);
            return result.MatchedCount == 1;
        }
        var fields = before.Values.Keys.ToArray();
        await using var command = new NpgsqlCommand { Connection = Postgres };
        command.CommandText = $"UPDATE {Quote(before.Table)} SET {string.Join(",", fields.Select((f, i) => $"{Column(f)}=@n{i}::{Cast(f)}"))} WHERE \"id\"=@id AND "
            + string.Join(" AND ", fields.Select((f, i) => $"{Column(f)} IS NOT DISTINCT FROM @o{i}::{Cast(f)}"));
        command.Parameters.AddWithValue("id", long.Parse(before.Id, CultureInfo.InvariantCulture));
        for (var i = 0; i < fields.Length; i++)
        {
            command.Parameters.AddWithValue("n" + i, NpgsqlTypes.NpgsqlDbType.Text, (object?)after.Values[fields[i]] ?? DBNull.Value);
            command.Parameters.AddWithValue("o" + i, NpgsqlTypes.NpgsqlDbType.Text, (object?)before.Values[fields[i]] ?? DBNull.Value);
        }
        return await command.ExecuteNonQueryAsync(ct) == 1;
    }

    public async Task<bool> MatchesAsync(StoredRecord record, CancellationToken ct)
    {
        // A no-op CAS checks every scoped field without changing application business columns.
        if (record.Store == "mongo")
        {
            var row = await _mongo.GetCollection<BsonDocument>(record.Table).Find(Builders<BsonDocument>.Filter.Eq("_id", ParseValue(record.Id))).FirstOrDefaultAsync(ct);
            return row is not null && MongoFields.All(f => record.Values.TryGetValue(f, out var value)
                ? row.TryGetValue(f, out var current) && current.Equals(ParseValue(value!)) : !row.Contains(f));
        }
        var fields = record.Values.Keys.ToArray();
        await using var cmd = new NpgsqlCommand($"SELECT {string.Join(",", fields.Select(f => Column(f) + "::text"))} FROM {Quote(record.Table)} WHERE \"id\"=@id", Postgres);
        cmd.Parameters.AddWithValue("id", long.Parse(record.Id, CultureInfo.InvariantCulture));
        await using var reader = await cmd.ExecuteReaderAsync(ct);
        if (!await reader.ReadAsync(ct)) return false;
        return fields.Select((f, i) => record.Values[f] == (reader.IsDBNull(i) ? null : reader.GetString(i))).All(x => x);
    }

    public async Task MapAsync(string key, string reference, string assetId, string state, CancellationToken ct)
    {
        await using var cmd = new NpgsqlCommand("INSERT INTO \"DocumentAssetMigrations\" (\"source_key\",\"reference\",\"asset_id\",\"state\") VALUES (@k,@r,@a,@s) ON CONFLICT (\"source_key\") DO UPDATE SET \"reference\"=@r,\"state\"=@s WHERE \"DocumentAssetMigrations\".\"asset_id\"=@a", Postgres);
        cmd.Parameters.AddWithValue("k", key); cmd.Parameters.AddWithValue("r", reference);
        cmd.Parameters.AddWithValue("a", assetId); cmd.Parameters.AddWithValue("s", state);
        if (await cmd.ExecuteNonQueryAsync(ct) != 1) throw new InvalidOperationException("Mapping conflict.");
    }
    public static BsonValue ParseValue(string value) => BsonDocument.Parse("{\"v\":" + value + "}")["v"];
    public async ValueTask DisposeAsync() => await Postgres.DisposeAsync();
}
