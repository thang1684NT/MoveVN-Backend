using System;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace MoveVN.Infrastructure.Persistence.Migrations
{
    /// <inheritdoc />
    public partial class AddAssistantAgentV2 : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.AddColumn<string>(
                name: "state_json",
                table: "assistant_conversations",
                type: "text",
                nullable: false,
                defaultValue: "{}");

            migrationBuilder.AddColumn<int>(
                name: "state_version",
                table: "assistant_conversations",
                type: "integer",
                nullable: false,
                defaultValue: 0);

            migrationBuilder.AddColumn<string>(
                name: "step_model",
                table: "ai_task_configs",
                type: "text",
                nullable: true);

            migrationBuilder.CreateTable(
                name: "assistant_booking_drafts",
                columns: table => new
                {
                    id = table.Column<Guid>(type: "uuid", nullable: false),
                    conversation_id = table.Column<Guid>(type: "uuid", nullable: false),
                    user_id = table.Column<long>(type: "bigint", nullable: false),
                    version = table.Column<int>(type: "integer", nullable: false),
                    status = table.Column<string>(type: "text", nullable: false),
                    slots_json = table.Column<string>(type: "text", nullable: false),
                    quote_json = table.Column<string>(type: "text", nullable: true),
                    previous_total = table.Column<decimal>(type: "numeric", nullable: true),
                    booking_id = table.Column<long>(type: "bigint", nullable: true),
                    created_at = table.Column<DateTime>(type: "timestamp with time zone", nullable: false),
                    updated_at = table.Column<DateTime>(type: "timestamp with time zone", nullable: false),
                    expires_at = table.Column<DateTime>(type: "timestamp with time zone", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_assistant_booking_drafts", x => x.id);
                    table.ForeignKey(
                        name: "FK_assistant_booking_drafts_assistant_conversations_conversati~",
                        column: x => x.conversation_id,
                        principalTable: "assistant_conversations",
                        principalColumn: "id",
                        onDelete: ReferentialAction.Cascade);
                });

            migrationBuilder.CreateTable(
                name: "assistant_case_backlog",
                columns: table => new
                {
                    id = table.Column<Guid>(type: "uuid", nullable: false),
                    conversation_id = table.Column<Guid>(type: "uuid", nullable: false),
                    message_id = table.Column<Guid>(type: "uuid", nullable: true),
                    reason = table.Column<string>(type: "text", nullable: false),
                    redacted_question = table.Column<string>(type: "text", nullable: false),
                    status = table.Column<string>(type: "text", nullable: false),
                    created_at = table.Column<DateTime>(type: "timestamp with time zone", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_assistant_case_backlog", x => x.id);
                });

            migrationBuilder.CreateTable(
                name: "assistant_confirmations",
                columns: table => new
                {
                    token_hash = table.Column<string>(type: "text", nullable: false),
                    conversation_id = table.Column<Guid>(type: "uuid", nullable: false),
                    user_id = table.Column<long>(type: "bigint", nullable: false),
                    draft_id = table.Column<Guid>(type: "uuid", nullable: true),
                    draft_version = table.Column<int>(type: "integer", nullable: false),
                    booking_id = table.Column<long>(type: "bigint", nullable: true),
                    kind = table.Column<string>(type: "text", nullable: false),
                    quote_hash = table.Column<string>(type: "text", nullable: false),
                    quote_json = table.Column<string>(type: "text", nullable: false),
                    created_at = table.Column<DateTime>(type: "timestamp with time zone", nullable: false),
                    expires_at = table.Column<DateTime>(type: "timestamp with time zone", nullable: false),
                    consumed_at = table.Column<DateTime>(type: "timestamp with time zone", nullable: true),
                    result_json = table.Column<string>(type: "text", nullable: true)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_assistant_confirmations", x => x.token_hash);
                    table.ForeignKey(
                        name: "FK_assistant_confirmations_assistant_conversations_conversatio~",
                        column: x => x.conversation_id,
                        principalTable: "assistant_conversations",
                        principalColumn: "id",
                        onDelete: ReferentialAction.Cascade);
                });

            migrationBuilder.CreateTable(
                name: "assistant_traces",
                columns: table => new
                {
                    id = table.Column<Guid>(type: "uuid", nullable: false),
                    conversation_id = table.Column<Guid>(type: "uuid", nullable: false),
                    message_id = table.Column<Guid>(type: "uuid", nullable: false),
                    step = table.Column<int>(type: "integer", nullable: false),
                    tool = table.Column<string>(type: "text", nullable: false),
                    args_json = table.Column<string>(type: "text", nullable: false),
                    status = table.Column<string>(type: "text", nullable: false),
                    latency_ms = table.Column<long>(type: "bigint", nullable: false),
                    result_summary = table.Column<string>(type: "text", nullable: false),
                    model = table.Column<string>(type: "text", nullable: true),
                    tokens = table.Column<int>(type: "integer", nullable: false),
                    created_at = table.Column<DateTime>(type: "timestamp with time zone", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_assistant_traces", x => x.id);
                });

            migrationBuilder.CreateIndex(
                name: "IX_assistant_booking_drafts_conversation_id",
                table: "assistant_booking_drafts",
                column: "conversation_id",
                unique: true);

            migrationBuilder.CreateIndex(
                name: "IX_assistant_case_backlog_message_id_reason",
                table: "assistant_case_backlog",
                columns: new[] { "message_id", "reason" },
                unique: true);

            migrationBuilder.CreateIndex(
                name: "IX_assistant_confirmations_conversation_id",
                table: "assistant_confirmations",
                column: "conversation_id");

            migrationBuilder.CreateIndex(
                name: "IX_assistant_confirmations_user_id_created_at",
                table: "assistant_confirmations",
                columns: new[] { "user_id", "created_at" });

            migrationBuilder.CreateIndex(
                name: "IX_assistant_traces_conversation_id_message_id_step",
                table: "assistant_traces",
                columns: new[] { "conversation_id", "message_id", "step" });
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropTable(
                name: "assistant_booking_drafts");

            migrationBuilder.DropTable(
                name: "assistant_case_backlog");

            migrationBuilder.DropTable(
                name: "assistant_confirmations");

            migrationBuilder.DropTable(
                name: "assistant_traces");

            migrationBuilder.DropColumn(
                name: "state_json",
                table: "assistant_conversations");

            migrationBuilder.DropColumn(
                name: "state_version",
                table: "assistant_conversations");

            migrationBuilder.DropColumn(
                name: "step_model",
                table: "ai_task_configs");
        }
    }
}
