using System;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace MoveVN.Infrastructure.Persistence.Migrations
{
    /// <inheritdoc />
    public partial class HardenCheckoutReturnTime : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.AddColumn<DateTime>(
                name: "actual_return_at",
                table: "InspectionReports",
                type: "timestamp with time zone",
                nullable: true);

            // Older checkout reused the customer's self-reported time. Reconstruct the
            // confirmation anchor for bookings still awaiting owner receipt; do not
            // invent an actual physical return timestamp for historical reports.
            migrationBuilder.Sql("""
                UPDATE "Bookings" AS b
                SET returned_at = COALESCE(
                    (SELECT MAX(h.created_at) FROM "BookingStatusHistory" h
                     WHERE h.booking_id = b.id AND h.to_status = 'Returned'), b.updated_at),
                    revision = revision + 1
                WHERE b.status = 'Returned' AND b.completed_at IS NULL;
                """);
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropColumn(
                name: "actual_return_at",
                table: "InspectionReports");
        }
    }
}
