using System.Text.Json;
using System.Text.RegularExpressions;
using FluentAssertions;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Infrastructure;
using Microsoft.EntityFrameworkCore.Migrations;
using Microsoft.EntityFrameworkCore.Migrations.Operations;
using Microsoft.Extensions.Options;
using MongoDB.Bson;
using MongoDB.Driver;
using MoveVN.Domain.Entities;
using MoveVN.Infrastructure.Persistence;
using MoveVN.Infrastructure.Persistence.Migrations;
using MoveVN.Infrastructure.Persistence.Mongo;
using Npgsql;

namespace MoveVN.Tests;

public class AssistantStorageMigrationTests
{
    [AssistantPostgresFact]
    public async Task Transfer_is_read_only_by_default_resumable_verified_and_archive_preserves_original_rows()
    {
        await using var f = await LegacyFixture.CreateAsync();
        var messages = new List<string>();
        var transfer = new AssistantStorageTransfer(f.Connection, f.Mongo);
        await transfer.RunAsync(false, false, 1, messages.Add, default);
        (await f.Mongo.Database.GetCollection<BsonDocument>("assistant_messages").CountDocumentsAsync(FilterDefinition<BsonDocument>.Empty)).Should().Be(0);
        await FluentActions.Awaiting(() => f.MigrateAsync(false)).Should().ThrowAsync<PostgresException>();
        using (var stop = new CancellationTokenSource())
        {
            await FluentActions.Awaiting(() => transfer.RunAsync(true, true, 1, line =>
            {
                if (line.StartsWith("assistant_messages: checked")) stop.Cancel();
            }, stop.Token)).Should().ThrowAsync<OperationCanceledException>();
        }
        await transfer.RunAsync(true, true, 1, messages.Add, default);
        await transfer.RunAsync(true, true, 1, messages.Add, default);
        await transfer.RunAsync(false, true, 1, messages.Add, default);
        await f.MigrateAsync(false);
        (await f.ScalarAsync("SELECT count(*) FROM assistant_messages_legacy")).Should().Be(1L);
        (await f.ScalarAsync("SELECT count(*) FROM assistant_business_links")).Should().Be(1L);
        (await f.ScalarAsync("SELECT draft_snapshot_json FROM assistant_confirmations")).Should().Be("{\"vehicleId\":12}");
        var stored = (await new MongoAssistantDocuments(f.Mongo).ReadAsync<AssistantMessage>(x => true, default)).Single();
        stored.Helpful.Should().BeFalse();
        using var result = JsonDocument.Parse(stored.ResultJson!);
        result.RootElement.GetProperty("text").GetString().Should().Be("Tiếng Việt");
        await f.MigrateAsync(true); // rollback before runtime was enabled restores the original tables
        (await f.ScalarAsync("SELECT count(*) FROM assistant_messages")).Should().Be(1L);
    }

    [AssistantPostgresFact]
    public async Task Invalid_json_or_source_changes_prevent_cutover_and_enabled_runtime_prevents_unsafe_downgrade()
    {
        await using var f = await LegacyFixture.CreateAsync();
        var transfer = new AssistantStorageTransfer(f.Connection, f.Mongo);
        await f.ExecuteAsync("UPDATE assistant_messages SET result_json='invalid-json'");
        await FluentActions.Awaiting(() => transfer.RunAsync(true, true, 10, _ => { }, default)).Should().ThrowAsync<Exception>();
        await FluentActions.Awaiting(() => f.MigrateAsync(false)).Should().ThrowAsync<PostgresException>();
        await f.ExecuteAsync("UPDATE assistant_messages SET result_json='{}'");
        await transfer.RunAsync(true, true, 10, _ => { }, default);
        await f.ExecuteAsync("UPDATE assistant_messages SET helpful=true");
        await FluentActions.Awaiting(() => f.MigrateAsync(false)).Should().ThrowAsync<PostgresException>();
        await transfer.RunAsync(true, true, 10, _ => { }, default);
        await f.MigrateAsync(false);
        await f.ExecuteAsync("INSERT INTO assistant_storage_cutover VALUES ('runtime_enabled','enabled',now())");
        await FluentActions.Awaiting(() => f.MigrateAsync(true)).Should().ThrowAsync<PostgresException>();
        (await f.ScalarAsync("SELECT count(*) FROM assistant_messages_legacy")).Should().Be(1L);
    }

    private sealed class LegacyFixture : IAsyncDisposable
    {
        private readonly string schema = "assistant_migration_" + Guid.NewGuid().ToString("N");
        public string Connection { get; }
        public MongoDbContext Mongo { get; }
        private LegacyFixture()
        {
            Connection = new NpgsqlConnectionStringBuilder(Environment.GetEnvironmentVariable("ASSISTANT_TEST_DB")) { SearchPath = schema, Pooling = false }.ConnectionString;
            Mongo = new MongoDbContext(Options.Create(new MongoDbSettings { ConnectionString = Environment.GetEnvironmentVariable("ASSISTANT_TEST_MONGO")!, DatabaseName = schema }));
        }
        public static async Task<LegacyFixture> CreateAsync()
        {
            var f = new LegacyFixture();
            await f.ExecuteAsync($"CREATE SCHEMA {f.schema}");
            await f.ExecuteAsync("""
                CREATE TABLE "Users" (id bigint PRIMARY KEY); INSERT INTO "Users" VALUES (1);
                CREATE TABLE "SupportTickets" (id bigint PRIMARY KEY); INSERT INTO "SupportTickets" VALUES (11);
                CREATE TABLE "TicketMessages" (id bigint PRIMARY KEY); INSERT INTO "TicketMessages" VALUES (12);
                CREATE TABLE "Bookings" (id bigint PRIMARY KEY); INSERT INTO "Bookings" VALUES (71);
                """);
            foreach (var type in AssistantStorageTransfer.Types.Append(typeof(AssistantConfirmation)))
            {
                var table = type == typeof(AssistantConfirmation) ? "assistant_confirmations" : MongoAssistantDocuments.Collection(type);
                var columns = type.GetProperties().Where(p => p.Name != "DraftSnapshotJson").Select(p =>
                {
                    var t = Nullable.GetUnderlyingType(p.PropertyType) ?? p.PropertyType;
                    var sqlType = t == typeof(Guid) ? "uuid" : t == typeof(DateTime) ? "timestamptz" : t == typeof(int) ? "integer" : t == typeof(long) ? "bigint" : t == typeof(bool) ? "boolean" : t == typeof(decimal) ? "numeric" : "text";
                    return $"{Snake(p.Name)} {sqlType}" + (p.Name is "Id" or "TokenHash" ? " PRIMARY KEY" : "");
                });
                await f.ExecuteAsync($"CREATE TABLE {table} ({string.Join(',', columns)})");
            }
            await f.ExecuteAsync("""
                ALTER TABLE assistant_confirmations ADD CONSTRAINT "FK_assistant_confirmations_assistant_conversations_conversatio~" FOREIGN KEY(conversation_id) REFERENCES assistant_conversations(id);
                CREATE INDEX "IX_assistant_confirmations_conversation_id" ON assistant_confirmations(conversation_id);
                """);
            var conversation = new AssistantConversation { UserId = 1, TicketId = 11, StateJson = "{\"filters\":{\"province\":\"Hà Nội\"}}" };
            var message = new AssistantMessage { ConversationId = conversation.Id, TicketMessageId = 12, Helpful = false, ResultJson = "{\"text\":\"Tiếng Việt\",\"total\":123456789.123456789}" };
            var draft = new AssistantBookingDraft { ConversationId = conversation.Id, UserId = 1, BookingId = 71, PreviousTotal = 123456789.123456789m, SlotsJson = "{\"vehicleId\":12}" };
            await f.InsertAsync(conversation); await f.InsertAsync(message); await f.InsertAsync(draft);
            await f.InsertAsync(new AssistantTrace { ConversationId = conversation.Id, MessageId = message.Id });
            await f.InsertAsync(new AssistantCaseBacklog { ConversationId = conversation.Id, MessageId = message.Id, Reason = "feedback" });
            await f.InsertAsync(new AssistantConfirmation { TokenHash = "hash", ConversationId = conversation.Id, UserId = 1, DraftId = draft.Id });
            return f;
        }
        private static string Snake(string value) => Regex.Replace(value, "(?<!^)([A-Z])", "_$1").ToLowerInvariant();
        private async Task InsertAsync(object row)
        {
            var table = row is AssistantConfirmation ? "assistant_confirmations" : MongoAssistantDocuments.Collection(row.GetType());
            var payload = JsonSerializer.Serialize(row.GetType().GetProperties().Where(p => p.Name != "DraftSnapshotJson").ToDictionary(p => Snake(p.Name), p => p.GetValue(row)));
            await using var sql = new NpgsqlConnection(Connection); await sql.OpenAsync();
            await using var command = new NpgsqlCommand($"INSERT INTO {table} SELECT * FROM json_populate_record(NULL::{table}, @payload::json)", sql);
            command.Parameters.AddWithValue("payload", payload); await command.ExecuteNonQueryAsync();
        }
        public async Task MigrateAsync(bool down)
        {
            await using var db = new AppDbContext(new DbContextOptionsBuilder<AppDbContext>().UseNpgsql(Connection).Options);
            var migration = new SplitAssistantStorage();
            var operations = down ? migration.DownOperations : migration.UpOperations;
            var commands = db.GetService<IMigrationsSqlGenerator>().Generate(operations, db.Model);
            await using var tx = await db.Database.BeginTransactionAsync();
            foreach (var command in commands) await db.Database.ExecuteSqlRawAsync(command.CommandText);
            await tx.CommitAsync();
        }
        public async Task ExecuteAsync(string text)
        {
            await using var sql = new NpgsqlConnection(Connection); await sql.OpenAsync();
            await using var command = new NpgsqlCommand(text, sql); await command.ExecuteNonQueryAsync();
        }
        public async Task<object?> ScalarAsync(string text)
        {
            await using var sql = new NpgsqlConnection(Connection); await sql.OpenAsync();
            await using var command = new NpgsqlCommand(text, sql); return await command.ExecuteScalarAsync();
        }
        public async ValueTask DisposeAsync()
        {
            await ExecuteAsync($"DROP SCHEMA {schema} CASCADE");
            await Mongo.Database.Client.DropDatabaseAsync(schema);
        }
    }
}
