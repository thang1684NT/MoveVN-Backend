using System;
using Microsoft.EntityFrameworkCore.Migrations;
using Npgsql.EntityFrameworkCore.PostgreSQL.Metadata;

#nullable disable

namespace MoveVN.Infrastructure.Persistence.Migrations
{
    /// <inheritdoc />
    public partial class SplitAssistantStorage : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            // A populated source cannot be archived until the explicit transfer command verified it.
            migrationBuilder.Sql("""
                CREATE TABLE IF NOT EXISTS assistant_storage_cutover (name text PRIMARY KEY, digest text NOT NULL, verified_at timestamptz NOT NULL);
                DO $$ DECLARE source_name text; actual text; verified text; BEGIN
                  FOREACH source_name IN ARRAY ARRAY['assistant_conversations','assistant_messages','assistant_booking_drafts','assistant_case_backlog','assistant_traces'] LOOP
                    EXECUTE format('LOCK TABLE %I IN ACCESS EXCLUSIVE MODE', source_name);
                    EXECUTE format($query$SELECT md5(coalesce(string_agg(md5(row_to_json(t)::text), '' ORDER BY id), '')) FROM %I t$query$, source_name) INTO actual;
                    SELECT digest INTO verified FROM assistant_storage_cutover WHERE name = source_name;
                    IF actual <> md5('') AND (verified IS NULL OR verified <> actual) THEN
                      RAISE EXCEPTION 'Run AssistantStorageMigrator with writes paused before archiving %', source_name;
                    END IF;
                  END LOOP;
                END $$;
                """);
            migrationBuilder.DropForeignKey(
                name: "FK_assistant_confirmations_assistant_conversations_conversatio~",
                table: "assistant_confirmations");

            migrationBuilder.DropIndex(
                name: "IX_assistant_confirmations_conversation_id",
                table: "assistant_confirmations");

            migrationBuilder.AddColumn<string>(
                name: "draft_snapshot_json",
                table: "assistant_confirmations",
                type: "text",
                nullable: true);

            migrationBuilder.CreateTable(
                name: "assistant_business_links",
                columns: table => new
                {
                    key = table.Column<string>(type: "text", nullable: false),
                    conversation_id = table.Column<Guid>(type: "uuid", nullable: false),
                    ticket_id = table.Column<long>(type: "bigint", nullable: false),
                    ticket_message_id = table.Column<long>(type: "bigint", nullable: true),
                    content_hash = table.Column<string>(type: "text", nullable: true)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_assistant_business_links", x => x.key);
                });

            migrationBuilder.CreateTable(
                name: "assistant_sync_outbox",
                columns: table => new
                {
                    id = table.Column<long>(type: "bigint", nullable: false)
                        .Annotation("Npgsql:ValueGenerationStrategy", NpgsqlValueGenerationStrategy.IdentityByDefaultColumn),
                    conversation_id = table.Column<Guid>(type: "uuid", nullable: false),
                    payload_json = table.Column<string>(type: "text", nullable: false),
                    created_at = table.Column<DateTime>(type: "timestamp with time zone", nullable: false),
                    attempts = table.Column<int>(type: "integer", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_assistant_sync_outbox", x => x.id);
                });

            migrationBuilder.CreateIndex(
                name: "IX_assistant_business_links_ticket_id",
                table: "assistant_business_links",
                column: "ticket_id");

            migrationBuilder.CreateIndex(
                name: "IX_assistant_sync_outbox_conversation_id_id",
                table: "assistant_sync_outbox",
                columns: new[] { "conversation_id", "id" });
            migrationBuilder.Sql("""
                INSERT INTO assistant_business_links(key, conversation_id, ticket_id)
                SELECT 'handoff:' || replace(id::text, '-', ''), id, ticket_id FROM assistant_conversations WHERE ticket_id IS NOT NULL;
                UPDATE assistant_confirmations a SET draft_snapshot_json = d.slots_json
                FROM assistant_booking_drafts d WHERE a.draft_id = d.id;
                ALTER TABLE assistant_booking_drafts RENAME TO assistant_booking_drafts_legacy;
                ALTER TABLE assistant_case_backlog RENAME TO assistant_case_backlog_legacy;
                ALTER TABLE assistant_messages RENAME TO assistant_messages_legacy;
                ALTER TABLE assistant_traces RENAME TO assistant_traces_legacy;
                ALTER TABLE assistant_conversations RENAME TO assistant_conversations_legacy;
                """);
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            // Deliberately fail closed: a downgrade after live Mongo writes would lose history.
            migrationBuilder.Sql("""
                DO $$ BEGIN
                  IF EXISTS (SELECT 1 FROM assistant_storage_cutover WHERE name = 'runtime_enabled') THEN
                    RAISE EXCEPTION 'Pause writes and reverse-sync MongoDB before rollback. See ASSISTANT_STORAGE.md';
                  END IF;
                END $$;
                ALTER TABLE assistant_conversations_legacy RENAME TO assistant_conversations;
                ALTER TABLE assistant_messages_legacy RENAME TO assistant_messages;
                ALTER TABLE assistant_booking_drafts_legacy RENAME TO assistant_booking_drafts;
                ALTER TABLE assistant_case_backlog_legacy RENAME TO assistant_case_backlog;
                ALTER TABLE assistant_traces_legacy RENAME TO assistant_traces;
                ALTER TABLE assistant_confirmations ADD CONSTRAINT "FK_assistant_confirmations_assistant_conversations_conversatio~"
                  FOREIGN KEY (conversation_id) REFERENCES assistant_conversations(id) ON DELETE CASCADE;
                CREATE INDEX "IX_assistant_confirmations_conversation_id" ON assistant_confirmations(conversation_id);
                DROP TABLE assistant_business_links;
                DROP TABLE assistant_sync_outbox;
                ALTER TABLE assistant_confirmations DROP COLUMN draft_snapshot_json;
                """);
        }
    }
}
