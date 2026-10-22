using System;
using Microsoft.EntityFrameworkCore.Migrations;
using Npgsql.EntityFrameworkCore.PostgreSQL.Metadata;

#nullable disable

namespace MoveVN.Infrastructure.Persistence.Migrations
{
    /// <inheritdoc />
    public partial class AddTrafficFineWorkflow : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropIndex(
                name: "IX_Disputes_booking_id",
                table: "Disputes");

            migrationBuilder.AddColumn<bool>(
                name: "is_traffic_fine",
                table: "Disputes",
                type: "boolean",
                nullable: false,
                defaultValue: false);

            // Classify legacy fines without inventing notice details or payment evidence.
            migrationBuilder.Sql("""
                UPDATE "Disputes" AS d
                SET is_traffic_fine = TRUE
                FROM "Reports" AS r
                WHERE d.report_id = r.id AND r.report_type = 'TrafficFine';
                """);

            migrationBuilder.CreateTable(
                name: "TrafficFineCases",
                columns: table => new
                {
                    id = table.Column<long>(type: "bigint", nullable: false)
                        .Annotation("Npgsql:ValueGenerationStrategy", NpgsqlValueGenerationStrategy.IdentityByDefaultColumn),
                    dispute_id = table.Column<long>(type: "bigint", nullable: false),
                    version = table.Column<int>(type: "integer", nullable: false, defaultValue: 1),
                    notice_key = table.Column<string>(type: "character varying(64)", maxLength: 64, nullable: false),
                    notice_number = table.Column<string>(type: "text", nullable: false),
                    issuing_authority = table.Column<string>(type: "text", nullable: false),
                    license_plate = table.Column<string>(type: "text", nullable: false),
                    violation_at = table.Column<DateTime>(type: "timestamp with time zone", nullable: false),
                    due_at = table.Column<DateTime>(type: "timestamp with time zone", nullable: false),
                    amount = table.Column<decimal>(type: "numeric(18,0)", precision: 18, scale: 0, nullable: false),
                    payment_mode = table.Column<string>(type: "text", nullable: false),
                    owner_paid_at = table.Column<DateTime>(type: "timestamp with time zone", nullable: true),
                    owner_payment_evidence_urls = table.Column<string>(type: "text", nullable: true),
                    status = table.Column<string>(type: "text", nullable: false),
                    rental_start_at = table.Column<DateTime>(type: "timestamp with time zone", nullable: false),
                    rental_end_at = table.Column<DateTime>(type: "timestamp with time zone", nullable: false),
                    has_confirmed_rental_times = table.Column<bool>(type: "boolean", nullable: false),
                    matches_rental_period = table.Column<bool>(type: "boolean", nullable: false),
                    verified_by = table.Column<long>(type: "bigint", nullable: true),
                    verified_at = table.Column<DateTime>(type: "timestamp with time zone", nullable: true),
                    verification_note = table.Column<string>(type: "text", nullable: true),
                    customer_responded_at = table.Column<DateTime>(type: "timestamp with time zone", nullable: true),
                    customer_response = table.Column<string>(type: "text", nullable: true),
                    rejection_reason = table.Column<string>(type: "text", nullable: true),
                    resolved_at = table.Column<DateTime>(type: "timestamp with time zone", nullable: true),
                    created_at = table.Column<DateTime>(type: "timestamp with time zone", nullable: false),
                    updated_at = table.Column<DateTime>(type: "timestamp with time zone", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_TrafficFineCases", x => x.id);
                    table.ForeignKey(
                        name: "FK_TrafficFineCases_Disputes_dispute_id",
                        column: x => x.dispute_id,
                        principalTable: "Disputes",
                        principalColumn: "id",
                        onDelete: ReferentialAction.Restrict);
                });

            migrationBuilder.CreateTable(
                name: "TrafficFinePaymentProofs",
                columns: table => new
                {
                    id = table.Column<long>(type: "bigint", nullable: false)
                        .Annotation("Npgsql:ValueGenerationStrategy", NpgsqlValueGenerationStrategy.IdentityByDefaultColumn),
                    owner_receipt_confirmed_at = table.Column<DateTime>(type: "timestamp with time zone", nullable: true),
                    traffic_fine_case_id = table.Column<long>(type: "bigint", nullable: false),
                    submitted_by = table.Column<long>(type: "bigint", nullable: false),
                    amount = table.Column<decimal>(type: "numeric(18,0)", precision: 18, scale: 0, nullable: false),
                    paid_at = table.Column<DateTime>(type: "timestamp with time zone", nullable: false),
                    evidence_urls = table.Column<string>(type: "text", nullable: false),
                    transaction_reference = table.Column<string>(type: "text", nullable: false),
                    note = table.Column<string>(type: "text", nullable: false),
                    status = table.Column<string>(type: "text", nullable: false),
                    reviewed_by = table.Column<long>(type: "bigint", nullable: true),
                    reviewed_at = table.Column<DateTime>(type: "timestamp with time zone", nullable: true),
                    review_note = table.Column<string>(type: "text", nullable: true),
                    created_at = table.Column<DateTime>(type: "timestamp with time zone", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_TrafficFinePaymentProofs", x => x.id);
                    table.ForeignKey(
                        name: "FK_TrafficFinePaymentProofs_TrafficFineCases_traffic_fine_case~",
                        column: x => x.traffic_fine_case_id,
                        principalTable: "TrafficFineCases",
                        principalColumn: "id",
                        onDelete: ReferentialAction.Restrict);
                });

            migrationBuilder.CreateIndex(
                name: "IX_Disputes_booking_id",
                table: "Disputes",
                column: "booking_id",
                unique: true,
                filter: "status <> 'Resolved' AND is_traffic_fine = FALSE");

            migrationBuilder.CreateIndex(
                name: "IX_TrafficFineCases_dispute_id",
                table: "TrafficFineCases",
                column: "dispute_id",
                unique: true);

            migrationBuilder.CreateIndex(
                name: "UX_TrafficFineCases_NoticeKey",
                table: "TrafficFineCases",
                column: "notice_key",
                unique: true,
                filter: "status <> 'Rejected'");

            migrationBuilder.CreateIndex(
                name: "IX_TrafficFinePaymentProofs_traffic_fine_case_id",
                table: "TrafficFinePaymentProofs",
                column: "traffic_fine_case_id");
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropTable(
                name: "TrafficFinePaymentProofs");

            migrationBuilder.DropTable(
                name: "TrafficFineCases");

            migrationBuilder.DropIndex(
                name: "IX_Disputes_booking_id",
                table: "Disputes");

            migrationBuilder.DropColumn(
                name: "is_traffic_fine",
                table: "Disputes");

            migrationBuilder.CreateIndex(
                name: "IX_Disputes_booking_id",
                table: "Disputes",
                column: "booking_id",
                unique: true,
                filter: "status <> 'Resolved'");
        }
    }
}
