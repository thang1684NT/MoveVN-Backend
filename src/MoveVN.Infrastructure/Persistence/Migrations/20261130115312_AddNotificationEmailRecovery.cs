using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace MoveVN.Infrastructure.Persistence.Migrations
{
    /// <inheritdoc />
    public partial class AddNotificationEmailRecovery : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.AddColumn<bool>(
                name: "email_queue_pending",
                table: "Notifications",
                type: "boolean",
                nullable: false,
                defaultValue: false);

            migrationBuilder.AddColumn<long>(
                name: "notification_id",
                table: "EmailLogs",
                type: "bigint",
                nullable: true);

            migrationBuilder.CreateIndex(
                name: "IX_Notifications_email_queue_pending_id",
                table: "Notifications",
                columns: new[] { "email_queue_pending", "id" },
                filter: "email_queue_pending = TRUE");

            migrationBuilder.CreateIndex(
                name: "IX_EmailLogs_notification_id",
                table: "EmailLogs",
                column: "notification_id",
                unique: true,
                filter: "notification_id IS NOT NULL");
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropIndex(
                name: "IX_Notifications_email_queue_pending_id",
                table: "Notifications");

            migrationBuilder.DropIndex(
                name: "IX_EmailLogs_notification_id",
                table: "EmailLogs");

            migrationBuilder.DropColumn(
                name: "email_queue_pending",
                table: "Notifications");

            migrationBuilder.DropColumn(
                name: "notification_id",
                table: "EmailLogs");
        }
    }
}
