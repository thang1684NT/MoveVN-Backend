using System;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace MoveVN.Infrastructure.Persistence.Migrations
{
    /// <inheritdoc />
    public partial class OperationsWorkflowCompletion : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropIndex(
                name: "IX_ViolationReports_reporter_id_target_type_target_id",
                table: "ViolationReports");

            migrationBuilder.AddColumn<string>(
                name: "appeal_json",
                table: "ViolationReports",
                type: "text",
                nullable: true);

            migrationBuilder.AddColumn<bool>(
                name: "appeal_pending",
                table: "ViolationReports",
                type: "boolean",
                nullable: false,
                defaultValue: false);

            migrationBuilder.AddColumn<string>(
                name: "chat_evidence_json",
                table: "ViolationReports",
                type: "text",
                nullable: true);

            migrationBuilder.AddColumn<string>(
                name: "chat_message_id",
                table: "ViolationReports",
                type: "character varying(24)",
                maxLength: 24,
                nullable: true);

            migrationBuilder.AddColumn<DateTime>(
                name: "closed_at",
                table: "SupportTickets",
                type: "timestamp with time zone",
                nullable: true);

            migrationBuilder.AddColumn<DateTime>(
                name: "reopen_requested_at",
                table: "SupportTickets",
                type: "timestamp with time zone",
                nullable: true);

            // The previous implementation stored the last closing timestamp in resolved_at.
            // Preserve it as closed_at and recover the first resolution from the latest SLA cycle.
            migrationBuilder.Sql("""
                UPDATE "SupportTickets" SET closed_at = resolved_at WHERE status = 'Closed';
                UPDATE "SupportTickets" AS ticket SET resolved_at = cycle.resolved_at
                FROM (
                    SELECT DISTINCT ON (ticket_id) ticket_id, resolved_at
                    FROM "SupportSlaCycles" ORDER BY ticket_id, number DESC
                ) AS cycle
                WHERE ticket.id = cycle.ticket_id AND ticket.status IN ('Resolved', 'Closed')
                  AND cycle.resolved_at IS NOT NULL;
                """);

            migrationBuilder.CreateIndex(
                name: "IX_ViolationReports_reporter_id_chat_message_id",
                table: "ViolationReports",
                columns: new[] { "reporter_id", "chat_message_id" },
                unique: true,
                filter: "chat_message_id IS NOT NULL");

            migrationBuilder.CreateIndex(
                name: "IX_ViolationReports_reporter_id_target_type_target_id",
                table: "ViolationReports",
                columns: new[] { "reporter_id", "target_type", "target_id" },
                unique: true,
                filter: "chat_message_id IS NULL AND status IN ('Open', 'InReview')");
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropIndex(
                name: "IX_ViolationReports_reporter_id_chat_message_id",
                table: "ViolationReports");

            migrationBuilder.DropIndex(
                name: "IX_ViolationReports_reporter_id_target_type_target_id",
                table: "ViolationReports");

            migrationBuilder.DropColumn(
                name: "appeal_json",
                table: "ViolationReports");

            migrationBuilder.DropColumn(
                name: "appeal_pending",
                table: "ViolationReports");

            migrationBuilder.DropColumn(
                name: "chat_evidence_json",
                table: "ViolationReports");

            migrationBuilder.DropColumn(
                name: "chat_message_id",
                table: "ViolationReports");

            migrationBuilder.DropColumn(
                name: "closed_at",
                table: "SupportTickets");

            migrationBuilder.DropColumn(
                name: "reopen_requested_at",
                table: "SupportTickets");

            migrationBuilder.CreateIndex(
                name: "IX_ViolationReports_reporter_id_target_type_target_id",
                table: "ViolationReports",
                columns: new[] { "reporter_id", "target_type", "target_id" },
                unique: true,
                filter: "status IN ('Open', 'InReview')");
        }
    }
}
