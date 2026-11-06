using System;
using Microsoft.EntityFrameworkCore.Migrations;
using NpgsqlTypes;

#nullable disable

namespace MoveVN.Infrastructure.Persistence.Migrations
{
    /// <inheritdoc />
    public partial class AssistantV3DurabilityAndPolicyRevisions : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.AddColumn<string>(
                name: "content_hash",
                table: "CmsPages",
                type: "text",
                nullable: false,
                defaultValue: "");

            migrationBuilder.AddColumn<DateTime>(
                name: "effective_from_utc",
                table: "CmsPages",
                type: "timestamp with time zone",
                nullable: true);

            migrationBuilder.AddColumn<DateTime>(
                name: "effective_to_utc",
                table: "CmsPages",
                type: "timestamp with time zone",
                nullable: true);

            migrationBuilder.AddColumn<string>(
                name: "policy_key",
                table: "CmsPages",
                type: "text",
                nullable: true);

            migrationBuilder.AddColumn<string>(
                name: "policy_scope",
                table: "CmsPages",
                type: "text",
                nullable: false,
                defaultValue: "public");

            migrationBuilder.AddColumn<int>(
                name: "supersedes_page_id",
                table: "CmsPages",
                type: "integer",
                nullable: true);

            migrationBuilder.AddColumn<DateTime>(
                name: "guard_start_at",
                table: "Bookings",
                type: "timestamp with time zone",
                nullable: true);

            migrationBuilder.AddColumn<DateTime>(
                name: "guard_until_at",
                table: "Bookings",
                type: "timestamp with time zone",
                nullable: true);

            migrationBuilder.AddColumn<string>(
                name: "request_hash",
                table: "assistant_confirmations",
                type: "text",
                nullable: true);

            migrationBuilder.AddColumn<NpgsqlRange<DateTime>>(
                name: "guarded_period",
                table: "Bookings",
                type: "tstzrange",
                nullable: false,
                computedColumnSql: "tstzrange(guard_start_at, guard_until_at, '[)')",
                stored: true);

            migrationBuilder.CreateTable(
                name: "assistant_operation_receipts",
                columns: table => new
                {
                    operation_id = table.Column<Guid>(type: "uuid", nullable: false),
                    actor_id = table.Column<long>(type: "bigint", nullable: false),
                    conversation_id = table.Column<Guid>(type: "uuid", nullable: false),
                    kind = table.Column<string>(type: "text", nullable: false),
                    idempotency_key = table.Column<string>(type: "text", nullable: false),
                    payload_hash = table.Column<string>(type: "text", nullable: false),
                    status = table.Column<string>(type: "text", nullable: false),
                    turn_sequence = table.Column<long>(type: "bigint", nullable: false),
                    projection_sequence = table.Column<long>(type: "bigint", nullable: false),
                    required_projection_sequence = table.Column<long>(type: "bigint", nullable: false),
                    state_version = table.Column<int>(type: "integer", nullable: false),
                    draft_version = table.Column<int>(type: "integer", nullable: true),
                    attempt_id = table.Column<Guid>(type: "uuid", nullable: true),
                    lease_until = table.Column<DateTime>(type: "timestamp with time zone", nullable: true),
                    accepted_at = table.Column<DateTime>(type: "timestamp with time zone", nullable: false),
                    started_at = table.Column<DateTime>(type: "timestamp with time zone", nullable: true),
                    deadline_at = table.Column<DateTime>(type: "timestamp with time zone", nullable: true),
                    completed_at = table.Column<DateTime>(type: "timestamp with time zone", nullable: true),
                    updated_at = table.Column<DateTime>(type: "timestamp with time zone", nullable: false),
                    error_code = table.Column<string>(type: "text", nullable: true),
                    outcome = table.Column<string>(type: "text", nullable: true),
                    variant = table.Column<string>(type: "text", nullable: true),
                    work_class = table.Column<string>(type: "text", nullable: true),
                    resource_id = table.Column<long>(type: "bigint", nullable: true),
                    result_document_id = table.Column<Guid>(type: "uuid", nullable: true),
                    result_json = table.Column<string>(type: "text", nullable: true)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_assistant_operation_receipts", x => x.operation_id);
                });

            migrationBuilder.CreateTable(
                name: "cms_policy_revisions",
                columns: table => new
                {
                    page_id = table.Column<int>(type: "integer", nullable: false),
                    version = table.Column<int>(type: "integer", nullable: false),
                    snapshot_json = table.Column<string>(type: "text", nullable: false),
                    content_hash = table.Column<string>(type: "text", nullable: false),
                    recorded_at = table.Column<DateTime>(type: "timestamp with time zone", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_cms_policy_revisions", x => new { x.page_id, x.version });
                });

            migrationBuilder.CreateIndex(
                name: "IX_Payments_idempotency_key",
                table: "Payments",
                column: "idempotency_key",
                unique: true,
                filter: "idempotency_key LIKE 'assistant:%'");

            migrationBuilder.CreateIndex(
                name: "IX_assistant_operation_receipts_actor_id_conversation_id_kind_~",
                table: "assistant_operation_receipts",
                columns: new[] { "actor_id", "conversation_id", "kind", "idempotency_key" },
                unique: true);

            migrationBuilder.CreateIndex(
                name: "IX_assistant_operation_receipts_conversation_id_turn_sequence",
                table: "assistant_operation_receipts",
                columns: new[] { "conversation_id", "turn_sequence" });

            migrationBuilder.CreateIndex(
                name: "IX_assistant_operation_receipts_kind_status_deadline_at",
                table: "assistant_operation_receipts",
                columns: new[] { "kind", "status", "deadline_at" });

            // This migration is scaffolded/reviewed offline. Deployment must pause availability writes.
            // Existing paid conflicts are reported, never silently cancelled or charged differently.
            migrationBuilder.Sql("""
                CREATE EXTENSION IF NOT EXISTS btree_gist WITH SCHEMA public;
                DO $$ BEGIN
                    PERFORM set_config('search_path', current_setting('search_path') || ', public, extensions', true);
                END $$;
                LOCK TABLE "Bookings" IN ACCESS EXCLUSIVE MODE;
                DO $$ BEGIN
                    IF EXISTS (SELECT 1 FROM "Bookings" WHERE status IN ('DepositPaid','Confirmed','InProgress','Returning')
                        AND (end_date <= start_date OR NOT isfinite(start_date) OR NOT isfinite(end_date))) THEN
                        RAISE EXCEPTION 'Committed booking dates require remediation before installing overlap guard';
                    END IF;
                END $$;
                CREATE FUNCTION movevn_booking_guard_sync() RETURNS trigger LANGUAGE plpgsql AS $$
                BEGIN
                    PERFORM pg_advisory_xact_lock(20731, hashint8(NEW.vehicle_id));
                    IF NEW.status IN ('DepositPaid','Confirmed','InProgress','Returning') THEN
                        NEW.guard_start_at := NEW.start_date;
                        NEW.guard_until_at := NEW.end_date + interval '60 minutes';
                    ELSE
                        NEW.guard_start_at := NULL;
                        NEW.guard_until_at := NULL;
                    END IF;
                    RETURN NEW;
                END $$;
                CREATE TRIGGER movevn_booking_guard_sync BEFORE INSERT OR UPDATE ON "Bookings"
                    FOR EACH ROW EXECUTE FUNCTION movevn_booking_guard_sync();
                UPDATE "Bookings" SET guard_start_at = start_date WHERE status IN ('DepositPaid','Confirmed','InProgress','Returning');
                DO $$ BEGIN
                    IF EXISTS (SELECT 1 FROM "Bookings" a JOIN "Bookings" b ON a.vehicle_id=b.vehicle_id AND a.id<b.id
                        WHERE a.status IN ('DepositPaid','Confirmed','InProgress','Returning')
                          AND b.status IN ('DepositPaid','Confirmed','InProgress','Returning')
                          AND a.guarded_period && b.guarded_period) THEN
                        RAISE EXCEPTION 'Existing committed booking conflicts require manual remediation; no paid bookings were changed';
                    END IF;
                END $$;
                ALTER TABLE "Bookings" ADD CONSTRAINT bookings_guard_valid CHECK (
                    status NOT IN ('DepositPaid','Confirmed','InProgress','Returning') OR
                    (guard_start_at IS NOT NULL AND guard_until_at IS NOT NULL AND start_date < end_date
                     AND isfinite(start_date) AND isfinite(end_date)));
                ALTER TABLE "Bookings" ADD CONSTRAINT bookings_committed_no_overlap
                    EXCLUDE USING gist (vehicle_id WITH =, guarded_period WITH &&)
                    WHERE (status IN ('DepositPaid','Confirmed','InProgress','Returning'))
                    DEFERRABLE INITIALLY IMMEDIATE;
                UPDATE "CmsPages" SET content_hash = upper(encode(sha256(convert_to(content, 'UTF8')), 'hex'));
                INSERT INTO cms_policy_revisions(page_id,version,snapshot_json,content_hash,recorded_at)
                    SELECT id,version,to_jsonb(p)::text,content_hash,now() FROM "CmsPages" p
                    ON CONFLICT(page_id,version) DO NOTHING;
                CREATE FUNCTION movevn_policy_revision_immutable() RETURNS trigger LANGUAGE plpgsql AS $$
                BEGIN RAISE EXCEPTION 'Policy revisions are immutable'; END $$;
                CREATE TRIGGER movevn_policy_revision_immutable BEFORE UPDATE OR DELETE ON cms_policy_revisions
                    FOR EACH ROW EXECUTE FUNCTION movevn_policy_revision_immutable();
                """);
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.Sql("""
                DROP TRIGGER IF EXISTS movevn_policy_revision_immutable ON cms_policy_revisions;
                DROP FUNCTION IF EXISTS movevn_policy_revision_immutable();
                ALTER TABLE "Bookings" DROP CONSTRAINT IF EXISTS bookings_committed_no_overlap;
                ALTER TABLE "Bookings" DROP CONSTRAINT IF EXISTS bookings_guard_valid;
                DROP TRIGGER IF EXISTS movevn_booking_guard_sync ON "Bookings";
                DROP FUNCTION IF EXISTS movevn_booking_guard_sync();
                """);
            migrationBuilder.DropTable(
                name: "assistant_operation_receipts");

            migrationBuilder.DropTable(
                name: "cms_policy_revisions");

            migrationBuilder.DropIndex(
                name: "IX_Payments_idempotency_key",
                table: "Payments");

            migrationBuilder.DropColumn(
                name: "guarded_period",
                table: "Bookings");

            migrationBuilder.DropColumn(
                name: "content_hash",
                table: "CmsPages");

            migrationBuilder.DropColumn(
                name: "effective_from_utc",
                table: "CmsPages");

            migrationBuilder.DropColumn(
                name: "effective_to_utc",
                table: "CmsPages");

            migrationBuilder.DropColumn(
                name: "policy_key",
                table: "CmsPages");

            migrationBuilder.DropColumn(
                name: "policy_scope",
                table: "CmsPages");

            migrationBuilder.DropColumn(
                name: "supersedes_page_id",
                table: "CmsPages");

            migrationBuilder.DropColumn(
                name: "guard_start_at",
                table: "Bookings");

            migrationBuilder.DropColumn(
                name: "guard_until_at",
                table: "Bookings");

            migrationBuilder.DropColumn(
                name: "request_hash",
                table: "assistant_confirmations");
        }
    }
}
