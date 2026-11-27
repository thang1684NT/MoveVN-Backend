using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace MoveVN.Infrastructure.Persistence.Migrations
{
    /// <inheritdoc />
    public partial class AddVoucherClaimSnapshotFields : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            // Nullable snapshot fields preserve historical claims without inventing terms.
            migrationBuilder.AddColumn<string>(
                name: "snapshot_discount_type",
                table: "voucher_claims",
                type: "character varying(32)",
                nullable: true);

            migrationBuilder.AddColumn<decimal>(
                name: "snapshot_discount_value",
                table: "voucher_claims",
                type: "numeric(18,2)",
                nullable: true);

            migrationBuilder.AddColumn<decimal>(
                name: "snapshot_max_discount_amount",
                table: "voucher_claims",
                type: "numeric(18,2)",
                nullable: true);

            migrationBuilder.AddColumn<string>(
                name: "snapshot_vehicle_type",
                table: "voucher_claims",
                type: "character varying(32)",
                nullable: true);

            migrationBuilder.AddColumn<string>(
                name: "snapshot_who_bears",
                table: "voucher_claims",
                type: "character varying(32)",
                nullable: true);

            migrationBuilder.AddColumn<decimal>(
                name: "snapshot_owner_bears_percent",
                table: "voucher_claims",
                type: "numeric(18,2)",
                nullable: true);

            migrationBuilder.AddColumn<decimal>(
                name: "snapshot_min_order_amount",
                table: "voucher_claims",
                type: "numeric(18,2)",
                nullable: true);

            migrationBuilder.AddColumn<DateTime>(
                name: "snapshot_start_at",
                table: "voucher_claims",
                type: "timestamp with time zone",
                nullable: true);

            migrationBuilder.AddColumn<DateTime>(
                name: "snapshot_end_at",
                table: "voucher_claims",
                type: "timestamp with time zone",
                nullable: true);

            // Current operational state at claim time is retained for audit only.
            migrationBuilder.AddColumn<string>(
                name: "snapshot_approval_status",
                table: "voucher_claims",
                type: "character varying(32)",
                nullable: true);

            migrationBuilder.AddColumn<bool>(
                name: "snapshot_is_active",
                table: "voucher_claims",
                type: "boolean",
                nullable: true);

            migrationBuilder.AddColumn<long>(
                name: "snapshot_owner_id",
                table: "voucher_claims",
                type: "bigint",
                nullable: true);

            migrationBuilder.AddColumn<long>(
                name: "snapshot_created_by_user_id",
                table: "voucher_claims",
                type: "bigint",
                nullable: true);

            // Legacy claim flag
            migrationBuilder.AddColumn<bool>(
                name: "is_legacy_claim",
                table: "voucher_claims",
                type: "boolean",
                nullable: false,
                defaultValue: true);

            // All rows predating this migration lack trustworthy claim-time snapshots.
            // Mark them legacy, then make new rows default to non-legacy.
            migrationBuilder.AlterColumn<bool>(
                name: "is_legacy_claim",
                table: "voucher_claims",
                type: "boolean",
                nullable: false,
                defaultValue: false,
                oldClrType: typeof(bool),
                oldType: "boolean",
                oldDefaultValue: true);

            migrationBuilder.AddCheckConstraint(
                name: "ck_voucher_claim_snapshot_complete",
                table: "voucher_claims",
                sql: "is_legacy_claim OR (snapshot_discount_type IS NOT NULL AND snapshot_discount_value IS NOT NULL AND snapshot_vehicle_type IS NOT NULL AND snapshot_who_bears IS NOT NULL AND snapshot_start_at IS NOT NULL AND snapshot_approval_status IS NOT NULL AND snapshot_is_active IS NOT NULL AND (snapshot_who_bears <> 'Shared' OR snapshot_owner_bears_percent IS NOT NULL))");
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropCheckConstraint(
                name: "ck_voucher_claim_snapshot_complete",
                table: "voucher_claims");

            migrationBuilder.DropColumn(
                name: "snapshot_discount_type",
                table: "voucher_claims");

            migrationBuilder.DropColumn(
                name: "snapshot_discount_value",
                table: "voucher_claims");

            migrationBuilder.DropColumn(
                name: "snapshot_max_discount_amount",
                table: "voucher_claims");

            migrationBuilder.DropColumn(
                name: "snapshot_vehicle_type",
                table: "voucher_claims");

            migrationBuilder.DropColumn(
                name: "snapshot_who_bears",
                table: "voucher_claims");

            migrationBuilder.DropColumn(
                name: "snapshot_owner_bears_percent",
                table: "voucher_claims");

            migrationBuilder.DropColumn(
                name: "snapshot_min_order_amount",
                table: "voucher_claims");

            migrationBuilder.DropColumn(
                name: "snapshot_start_at",
                table: "voucher_claims");

            migrationBuilder.DropColumn(
                name: "snapshot_end_at",
                table: "voucher_claims");

            migrationBuilder.DropColumn(
                name: "snapshot_approval_status",
                table: "voucher_claims");

            migrationBuilder.DropColumn(
                name: "snapshot_is_active",
                table: "voucher_claims");

            migrationBuilder.DropColumn(
                name: "snapshot_owner_id",
                table: "voucher_claims");

            migrationBuilder.DropColumn(
                name: "snapshot_created_by_user_id",
                table: "voucher_claims");

            migrationBuilder.DropColumn(
                name: "is_legacy_claim",
                table: "voucher_claims");
        }
    }
}
