using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace MoveVN.Infrastructure.Persistence.Migrations
{
    /// <inheritdoc />
    public partial class AddBookingSupportLink : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.AddColumn<long>(
                name: "booking_id",
                table: "SupportTickets",
                type: "bigint",
                nullable: true);

            migrationBuilder.CreateIndex(
                name: "IX_SupportTickets_active_booking_user",
                table: "SupportTickets",
                columns: new[] { "booking_id", "user_id" },
                unique: true,
                filter: "booking_id IS NOT NULL AND status IN ('Open', 'InProgress')");

            migrationBuilder.AddForeignKey(
                name: "FK_SupportTickets_Bookings_booking_id",
                table: "SupportTickets",
                column: "booking_id",
                principalTable: "Bookings",
                principalColumn: "id",
                onDelete: ReferentialAction.Restrict);
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropForeignKey(
                name: "FK_SupportTickets_Bookings_booking_id",
                table: "SupportTickets");

            migrationBuilder.DropIndex(
                name: "IX_SupportTickets_active_booking_user",
                table: "SupportTickets");

            migrationBuilder.DropColumn(
                name: "booking_id",
                table: "SupportTickets");
        }
    }
}
