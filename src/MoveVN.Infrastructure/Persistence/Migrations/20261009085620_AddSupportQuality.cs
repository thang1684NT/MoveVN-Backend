using System;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace MoveVN.Infrastructure.Persistence.Migrations
{
    /// <inheritdoc />
    public partial class AddSupportQuality : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.CreateTable(
                name: "SupportSlaCycles",
                columns: table => new
                {
                    id = table.Column<Guid>(type: "uuid", nullable: false),
                    ticket_id = table.Column<long>(type: "bigint", nullable: false),
                    number = table.Column<int>(type: "integer", nullable: false),
                    priority = table.Column<string>(type: "character varying(10)", maxLength: 10, nullable: false),
                    started_at = table.Column<DateTime>(type: "timestamp with time zone", nullable: false),
                    response_due_at = table.Column<DateTime>(type: "timestamp with time zone", nullable: false),
                    resolution_due_at = table.Column<DateTime>(type: "timestamp with time zone", nullable: false),
                    warning_minutes = table.Column<int>(type: "integer", nullable: false),
                    first_response_at = table.Column<DateTime>(type: "timestamp with time zone", nullable: true),
                    first_responder_id = table.Column<long>(type: "bigint", nullable: true),
                    resolved_at = table.Column<DateTime>(type: "timestamp with time zone", nullable: true),
                    resolved_by = table.Column<long>(type: "bigint", nullable: true),
                    next_reminder_scan_at = table.Column<DateTime>(type: "timestamp with time zone", nullable: true)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_SupportSlaCycles", x => x.id);
                    table.ForeignKey(
                        name: "FK_SupportSlaCycles_SupportTickets_ticket_id",
                        column: x => x.ticket_id,
                        principalTable: "SupportTickets",
                        principalColumn: "id",
                        onDelete: ReferentialAction.Cascade);
                    table.ForeignKey(
                        name: "FK_SupportSlaCycles_Users_first_responder_id",
                        column: x => x.first_responder_id,
                        principalTable: "Users",
                        principalColumn: "id",
                        onDelete: ReferentialAction.SetNull);
                    table.ForeignKey(
                        name: "FK_SupportSlaCycles_Users_resolved_by",
                        column: x => x.resolved_by,
                        principalTable: "Users",
                        principalColumn: "id",
                        onDelete: ReferentialAction.SetNull);
                });

            migrationBuilder.CreateTable(
                name: "SupportSlaPolicies",
                columns: table => new
                {
                    priority = table.Column<string>(type: "character varying(10)", maxLength: 10, nullable: false),
                    enabled = table.Column<bool>(type: "boolean", nullable: false),
                    response_minutes = table.Column<int>(type: "integer", nullable: false),
                    resolution_minutes = table.Column<int>(type: "integer", nullable: false),
                    warning_minutes = table.Column<int>(type: "integer", nullable: false),
                    activated_at = table.Column<DateTime>(type: "timestamp with time zone", nullable: false),
                    updated_at = table.Column<DateTime>(type: "timestamp with time zone", nullable: false),
                    updated_by = table.Column<long>(type: "bigint", nullable: true),
                    version = table.Column<Guid>(type: "uuid", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_SupportSlaPolicies", x => x.priority);
                    table.CheckConstraint("ck_support_policy_minutes", "response_minutes BETWEEN 1 AND 43200 AND resolution_minutes BETWEEN response_minutes AND 43200 AND warning_minutes BETWEEN 1 AND response_minutes");
                    table.ForeignKey(
                        name: "FK_SupportSlaPolicies_Users_updated_by",
                        column: x => x.updated_by,
                        principalTable: "Users",
                        principalColumn: "id",
                        onDelete: ReferentialAction.SetNull);
                });

            migrationBuilder.CreateTable(
                name: "SupportTicketFeedback",
                columns: table => new
                {
                    id = table.Column<Guid>(type: "uuid", nullable: false),
                    ticket_id = table.Column<long>(type: "bigint", nullable: false),
                    cycle_number = table.Column<int>(type: "integer", nullable: false),
                    user_id = table.Column<long>(type: "bigint", nullable: false),
                    staff_id = table.Column<long>(type: "bigint", nullable: true),
                    rating = table.Column<int>(type: "integer", nullable: false),
                    comment = table.Column<string>(type: "character varying(1000)", maxLength: 1000, nullable: false),
                    created_at = table.Column<DateTime>(type: "timestamp with time zone", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_SupportTicketFeedback", x => x.id);
                    table.CheckConstraint("ck_support_feedback_rating", "rating BETWEEN 1 AND 5");
                    table.ForeignKey(
                        name: "FK_SupportTicketFeedback_SupportTickets_ticket_id",
                        column: x => x.ticket_id,
                        principalTable: "SupportTickets",
                        principalColumn: "id",
                        onDelete: ReferentialAction.Cascade);
                    table.ForeignKey(
                        name: "FK_SupportTicketFeedback_Users_staff_id",
                        column: x => x.staff_id,
                        principalTable: "Users",
                        principalColumn: "id",
                        onDelete: ReferentialAction.SetNull);
                    table.ForeignKey(
                        name: "FK_SupportTicketFeedback_Users_user_id",
                        column: x => x.user_id,
                        principalTable: "Users",
                        principalColumn: "id",
                        onDelete: ReferentialAction.Restrict);
                });

            migrationBuilder.CreateTable(
                name: "SupportSlaReminders",
                columns: table => new
                {
                    id = table.Column<Guid>(type: "uuid", nullable: false),
                    cycle_id = table.Column<Guid>(type: "uuid", nullable: false),
                    kind = table.Column<string>(type: "character varying(30)", maxLength: 30, nullable: false),
                    recipient_id = table.Column<long>(type: "bigint", nullable: false),
                    created_at = table.Column<DateTime>(type: "timestamp with time zone", nullable: false),
                    sent_at = table.Column<DateTime>(type: "timestamp with time zone", nullable: true),
                    cancelled_at = table.Column<DateTime>(type: "timestamp with time zone", nullable: true),
                    retry_at = table.Column<DateTime>(type: "timestamp with time zone", nullable: true),
                    lease_token = table.Column<Guid>(type: "uuid", nullable: true),
                    lease_until = table.Column<DateTime>(type: "timestamp with time zone", nullable: true),
                    attempts = table.Column<int>(type: "integer", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_SupportSlaReminders", x => x.id);
                    table.ForeignKey(
                        name: "FK_SupportSlaReminders_SupportSlaCycles_cycle_id",
                        column: x => x.cycle_id,
                        principalTable: "SupportSlaCycles",
                        principalColumn: "id",
                        onDelete: ReferentialAction.Cascade);
                    table.ForeignKey(
                        name: "FK_SupportSlaReminders_Users_recipient_id",
                        column: x => x.recipient_id,
                        principalTable: "Users",
                        principalColumn: "id",
                        onDelete: ReferentialAction.Cascade);
                });

            migrationBuilder.CreateIndex(
                name: "IX_SupportSlaCycles_first_responder_id",
                table: "SupportSlaCycles",
                column: "first_responder_id");

            migrationBuilder.CreateIndex(
                name: "IX_SupportSlaCycles_first_response_at_response_due_at",
                table: "SupportSlaCycles",
                columns: new[] { "first_response_at", "response_due_at" });

            migrationBuilder.CreateIndex(
                name: "IX_SupportSlaCycles_resolved_at_resolution_due_at",
                table: "SupportSlaCycles",
                columns: new[] { "resolved_at", "resolution_due_at" });

            migrationBuilder.CreateIndex(
                name: "IX_SupportSlaCycles_resolved_by",
                table: "SupportSlaCycles",
                column: "resolved_by");

            migrationBuilder.CreateIndex(
                name: "IX_SupportSlaCycles_ticket_id_number",
                table: "SupportSlaCycles",
                columns: new[] { "ticket_id", "number" },
                unique: true);

            migrationBuilder.CreateIndex(
                name: "IX_SupportSlaPolicies_updated_by",
                table: "SupportSlaPolicies",
                column: "updated_by");

            migrationBuilder.CreateIndex(
                name: "IX_SupportSlaReminders_cycle_id_kind_recipient_id",
                table: "SupportSlaReminders",
                columns: new[] { "cycle_id", "kind", "recipient_id" },
                unique: true);

            migrationBuilder.CreateIndex(
                name: "IX_SupportSlaReminders_recipient_id",
                table: "SupportSlaReminders",
                column: "recipient_id");

            migrationBuilder.CreateIndex(
                name: "IX_SupportSlaReminders_sent_at_cancelled_at_retry_at",
                table: "SupportSlaReminders",
                columns: new[] { "sent_at", "cancelled_at", "retry_at" });

            migrationBuilder.CreateIndex(
                name: "IX_SupportTicketFeedback_staff_id",
                table: "SupportTicketFeedback",
                column: "staff_id");

            migrationBuilder.CreateIndex(
                name: "IX_SupportTicketFeedback_ticket_id_cycle_number",
                table: "SupportTicketFeedback",
                columns: new[] { "ticket_id", "cycle_number" },
                unique: true);

            migrationBuilder.CreateIndex(
                name: "IX_SupportTicketFeedback_user_id",
                table: "SupportTicketFeedback",
                column: "user_id");

            // Activation uses the database clock when deployed, never a developer's scaffold date.
            migrationBuilder.Sql("""
                INSERT INTO "SupportSlaPolicies"
                    (priority, enabled, response_minutes, resolution_minutes, warning_minutes, activated_at, updated_at, version)
                VALUES
                    ('Urgent', TRUE, 30, 120, 10, CURRENT_TIMESTAMP, CURRENT_TIMESTAMP, '00000000-0000-0000-0000-000000000001'),
                    ('High', TRUE, 60, 240, 15, CURRENT_TIMESTAMP, CURRENT_TIMESTAMP, '00000000-0000-0000-0000-000000000002'),
                    ('Normal', TRUE, 120, 1440, 30, CURRENT_TIMESTAMP, CURRENT_TIMESTAMP, '00000000-0000-0000-0000-000000000003'),
                    ('Low', TRUE, 480, 2880, 60, CURRENT_TIMESTAMP, CURRENT_TIMESTAMP, '00000000-0000-0000-0000-000000000004');
                """);
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropTable(
                name: "SupportSlaPolicies");

            migrationBuilder.DropTable(
                name: "SupportSlaReminders");

            migrationBuilder.DropTable(
                name: "SupportTicketFeedback");

            migrationBuilder.DropTable(
                name: "SupportSlaCycles");
        }
    }
}
