using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace MoveVN.Infrastructure.Persistence.Migrations
{
    /// <inheritdoc />
    public partial class AddBookingDeliveryFields : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.AddColumn<decimal>(
                name: "delivery_distance_km",
                table: "Bookings",
                type: "numeric",
                nullable: true);

            migrationBuilder.AddColumn<decimal>(
                name: "delivery_fee",
                table: "Bookings",
                type: "numeric",
                nullable: false,
                defaultValue: 0m);

            migrationBuilder.AddColumn<decimal>(
                name: "pickup_latitude",
                table: "Bookings",
                type: "numeric",
                nullable: true);

            migrationBuilder.AddColumn<decimal>(
                name: "pickup_longitude",
                table: "Bookings",
                type: "numeric",
                nullable: true);

            migrationBuilder.AddColumn<decimal>(
                name: "return_latitude",
                table: "Bookings",
                type: "numeric",
                nullable: true);

            migrationBuilder.AddColumn<decimal>(
                name: "return_longitude",
                table: "Bookings",
                type: "numeric",
                nullable: true);
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropColumn(
                name: "delivery_distance_km",
                table: "Bookings");

            migrationBuilder.DropColumn(
                name: "delivery_fee",
                table: "Bookings");

            migrationBuilder.DropColumn(
                name: "pickup_latitude",
                table: "Bookings");

            migrationBuilder.DropColumn(
                name: "pickup_longitude",
                table: "Bookings");

            migrationBuilder.DropColumn(
                name: "return_latitude",
                table: "Bookings");

            migrationBuilder.DropColumn(
                name: "return_longitude",
                table: "Bookings");
        }
    }
}
