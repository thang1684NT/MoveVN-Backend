using System.Reflection;
using System.Text.RegularExpressions;
using MongoDB.Bson;
using MongoDB.Driver;
using MoveVN.Domain.Entities;
using Npgsql;

namespace MoveVN.Infrastructure.Persistence.Mongo;

public sealed class AssistantStorageTransfer(string connection, MongoDbContext mongo)
{
    public static readonly Type[] Types = [typeof(AssistantConversation), typeof(AssistantMessage), typeof(AssistantBookingDraft), typeof(AssistantCaseBacklog), typeof(AssistantTrace)];
    public async Task RunAsync(bool write, bool verify, int batchSize, Action<string> report, CancellationToken ct)
    {
        if (batchSize is < 1 or > 1000) throw new ArgumentOutOfRangeException(nameof(batchSize));
        var documents = new MongoAssistantDocuments(mongo);
        await documents.EnsureReadyAsync(ct);
        await using var sql = new NpgsqlConnection(connection);
        await sql.OpenAsync(ct);
        await using var tx = await sql.BeginTransactionAsync(System.Data.IsolationLevel.RepeatableRead, ct);
        if (write)
        {
            // Locks stop accidental old-version writers throughout the transfer. Maintenance remains
            // necessary after this transaction ends, until the guarded EF migration archives the tables.
            await ExecuteAsync("LOCK TABLE assistant_conversations, assistant_messages, assistant_booking_drafts, assistant_case_backlog, assistant_traces IN SHARE MODE");
            await ExecuteAsync("CREATE TABLE IF NOT EXISTS assistant_storage_cutover (name text PRIMARY KEY, digest text NOT NULL, verified_at timestamptz NOT NULL)");
            await using var live = new NpgsqlCommand("SELECT count(*) FROM assistant_storage_cutover WHERE name = 'runtime_enabled'", sql, tx);
            if ((long)(await live.ExecuteScalarAsync(ct))! != 0) throw new InvalidOperationException("Runtime already enabled.");
            await documents.EnsureIndexesAsync(ct);
        }
        await CheckReferencesAsync(sql, tx, report, ct);
        foreach (var type in Types)
        {
            var table = MongoAssistantDocuments.Collection(type);
            var target = mongo.Database.GetCollection<BsonDocument>(table, MongoAssistantDocuments.CollectionSettings);
            Guid? cursor = null;
            long count = 0;
            while (true)
            {
                var batch = new List<AssistantDocumentChange>();
                await using (var command = new NpgsqlCommand($"SELECT * FROM {table} {(cursor.HasValue ? "WHERE id > @cursor" : "")} ORDER BY id LIMIT @batch", sql, tx))
                {
                    if (cursor.HasValue) command.Parameters.AddWithValue("cursor", cursor.Value);
                    command.Parameters.AddWithValue("batch", batchSize);
                    await using var reader = await command.ExecuteReaderAsync(ct);
                    while (await reader.ReadAsync(ct))
                    {
                        cursor = reader.GetGuid(reader.GetOrdinal("id"));
                        try
                        {
                            var row = Activator.CreateInstance(type)!;
                            foreach (var property in type.GetProperties(BindingFlags.Public | BindingFlags.Instance))
                            {
                                var column = Regex.Replace(property.Name, "(?<!^)([A-Z])", "_$1").ToLowerInvariant();
                                var value = reader[column];
                                property.SetValue(row, value is DBNull ? null : value);
                            }
                            var change = MongoAssistantDocuments.Change(row);
                            if (MongoAssistantDocuments.ToBson(change).ToBson().Length > 15 * 1024 * 1024)
                                throw new InvalidOperationException("Source document exceeds the supported size.");
                            batch.Add(change);
                        }
                        catch
                        {
                            report($"Invalid source: {table}, id={cursor}");
                            throw;
                        }
                    }
                }
                if (batch.Count == 0) break;
                var changes = new List<AssistantDocumentChange>();
                foreach (var change in batch)
                {
                    var expected = MongoAssistantDocuments.ToBson(change);
                    var existing = await target.Find(Builders<BsonDocument>.Filter.Eq("_id", expected["_id"])).FirstOrDefaultAsync(ct);
                    if (existing != null)
                    {
                        if (existing.GetValue("_syncSequence", 0).ToInt64() > 0)
                            throw new InvalidOperationException("Live target documents cannot be overwritten by backfill.");
                        existing.Remove("_syncSequence");
                    }
                    if (existing == null || !existing.Equals(expected)) changes.Add(change);
                }
                if (write && changes.Count > 0) await documents.ApplyAsync(0, changes, ct);
                if (verify)
                    foreach (var change in batch)
                    {
                        var expected = MongoAssistantDocuments.ToBson(change);
                        var actual = await target.Find(Builders<BsonDocument>.Filter.Eq("_id", expected["_id"])).FirstOrDefaultAsync(ct);
                        actual?.Remove("_syncSequence");
                        if (actual == null || !actual.Equals(expected))
                        {
                            report($"Verification mismatch: {table}, id={expected["_id"]}");
                            throw new InvalidOperationException("Document mismatch.");
                        }
                    }
                count += batch.Count;
                report($"{table}: checked {count}, batch differences {changes.Count}");
            }
            var targetCount = await target.CountDocumentsAsync(FilterDefinition<BsonDocument>.Empty, cancellationToken: ct);
            if (verify && targetCount != count) throw new InvalidOperationException($"Count mismatch: {table}");
            report($"{table}: source={count}, target={targetCount}");
            if (write)
                await ExecuteAsync($"INSERT INTO assistant_storage_cutover(name,digest,verified_at) SELECT '{table}', md5(coalesce(string_agg(md5(row_to_json(t)::text), '' ORDER BY id), '')), now() FROM {table} t ON CONFLICT(name) DO UPDATE SET digest=excluded.digest, verified_at=excluded.verified_at");
        }
        await tx.CommitAsync(ct);
        report(write ? "All five collections verified. Keep writers stopped; apply the guarded SplitAssistantStorage EF migration next." : "Read-only checks completed; no cutover marker written.");
        async Task ExecuteAsync(string statement)
        {
            await using var command = new NpgsqlCommand(statement, sql, tx);
            await command.ExecuteNonQueryAsync(ct);
        }
    }

    private static async Task CheckReferencesAsync(NpgsqlConnection sql, NpgsqlTransaction tx, Action<string> report, CancellationToken ct)
    {
        var checks = new[]
        {
            "SELECT count(*) FROM assistant_conversations c LEFT JOIN \"Users\" u ON u.id=c.user_id WHERE u.id IS NULL",
            "SELECT count(*) FROM assistant_conversations c LEFT JOIN \"SupportTickets\" t ON t.id=c.ticket_id WHERE c.ticket_id IS NOT NULL AND t.id IS NULL",
            "SELECT count(*) FROM assistant_messages m LEFT JOIN assistant_conversations c ON c.id=m.conversation_id WHERE c.id IS NULL",
            "SELECT count(*) FROM assistant_messages m LEFT JOIN \"TicketMessages\" t ON t.id=m.ticket_message_id WHERE m.ticket_message_id IS NOT NULL AND t.id IS NULL",
            "SELECT count(*) FROM assistant_booking_drafts d LEFT JOIN assistant_conversations c ON c.id=d.conversation_id WHERE c.id IS NULL OR c.user_id<>d.user_id",
            "SELECT count(*) FROM assistant_confirmations a LEFT JOIN assistant_conversations c ON c.id=a.conversation_id WHERE c.id IS NULL OR c.user_id<>a.user_id",
            "SELECT count(*) FROM assistant_confirmations a LEFT JOIN assistant_booking_drafts d ON d.id=a.draft_id WHERE a.draft_id IS NOT NULL AND (d.id IS NULL OR d.conversation_id<>a.conversation_id OR d.user_id<>a.user_id)",
            "SELECT count(*) FROM assistant_booking_drafts d LEFT JOIN \"Bookings\" b ON b.id=d.booking_id WHERE d.booking_id IS NOT NULL AND b.id IS NULL",
            "SELECT count(*) FROM assistant_case_backlog b LEFT JOIN assistant_conversations c ON c.id=b.conversation_id WHERE c.id IS NULL",
            "SELECT count(*) FROM assistant_case_backlog b LEFT JOIN assistant_messages m ON m.id=b.message_id WHERE b.message_id IS NOT NULL AND (m.id IS NULL OR m.conversation_id<>b.conversation_id)",
            "SELECT count(*) FROM assistant_traces t LEFT JOIN assistant_messages m ON m.id=t.message_id WHERE m.id IS NULL OR m.conversation_id<>t.conversation_id"
        };
        for (var i = 0; i < checks.Length; i++)
        {
            await using var command = new NpgsqlCommand(checks[i], sql, tx);
            if ((long)(await command.ExecuteScalarAsync(ct))! != 0)
            {
                report($"Source reference validation failed: check {i + 1}");
                throw new InvalidOperationException("Source contains broken references.");
            }
        }
    }
}
