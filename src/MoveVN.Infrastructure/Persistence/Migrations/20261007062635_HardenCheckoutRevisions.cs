using System;
using Microsoft.EntityFrameworkCore.Migrations;
using Npgsql.EntityFrameworkCore.PostgreSQL.Metadata;

#nullable disable

namespace MoveVN.Infrastructure.Persistence.Migrations
{
    /// <inheritdoc />
    public partial class HardenCheckoutRevisions : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.AddColumn<int>(
                name: "version",
                table: "InspectionReports",
                type: "integer",
                nullable: false,
                defaultValue: 1);

            migrationBuilder.AddColumn<DateTime>(
                name: "checkout_adjustment_applied_at",
                table: "Disputes",
                type: "timestamp with time zone",
                nullable: true);

            migrationBuilder.AddColumn<string>(
                name: "checkout_adjustment_json",
                table: "Disputes",
                type: "text",
                nullable: true);

            migrationBuilder.CreateTable(
                name: "InspectionReportRevision",
                columns: table => new
                {
                    id = table.Column<long>(type: "bigint", nullable: false)
                        .Annotation("Npgsql:ValueGenerationStrategy", NpgsqlValueGenerationStrategy.IdentityByDefaultColumn),
                    inspection_report_id = table.Column<long>(type: "bigint", nullable: false),
                    version = table.Column<int>(type: "integer", nullable: false),
                    changed_by = table.Column<long>(type: "bigint", nullable: false),
                    reason = table.Column<string>(type: "text", nullable: false),
                    snapshot_json = table.Column<string>(type: "text", nullable: false),
                    created_at = table.Column<DateTime>(type: "timestamp with time zone", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_InspectionReportRevision", x => x.id);
                    table.ForeignKey(
                        name: "FK_InspectionReportRevision_InspectionReports_inspection_repor~",
                        column: x => x.inspection_report_id,
                        principalTable: "InspectionReports",
                        principalColumn: "id",
                        onDelete: ReferentialAction.Restrict);
                });

            migrationBuilder.CreateIndex(
                name: "IX_InspectionReportRevision_inspection_report_id_version",
                table: "InspectionReportRevision",
                columns: new[] { "inspection_report_id", "version" },
                unique: true);

            migrationBuilder.Sql("""
                INSERT INTO "InspectionReportRevision"
                    (inspection_report_id, version, changed_by, reason, snapshot_json, created_at)
                SELECT r.id, r.version, r.staff_id, 'Biên bản gốc khi bổ sung quản lý phiên bản',
                    json_build_object(
                        'ActualReturnAt', r.actual_return_at, 'OdometerKm', r.odometer_km,
                        'FuelLevel', r.fuel_level, 'DamageNoted', r.damage_noted,
                        'DamageDescription', r.damage_description, 'ReportPdfUrl', r.report_pdf_url,
                        'CustomerSignatureUrl', r.customer_signature_url,
                        'LateReturnFee', COALESCE((SELECT SUM(f.amount) FROM booking_surcharges f
                            WHERE f.booking_id = r.booking_id AND f.fee_type = 'LateReturn'
                            AND f.status <> 'Cancelled'), 0))::text,
                    r.created_at
                FROM "InspectionReports" r WHERE r.type = 'CheckOut';
                """);
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropTable(
                name: "InspectionReportRevision");

            migrationBuilder.DropColumn(
                name: "version",
                table: "InspectionReports");

            migrationBuilder.DropColumn(
                name: "checkout_adjustment_applied_at",
                table: "Disputes");

            migrationBuilder.DropColumn(
                name: "checkout_adjustment_json",
                table: "Disputes");
        }
    }
}
