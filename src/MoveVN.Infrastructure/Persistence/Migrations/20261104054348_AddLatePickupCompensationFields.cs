using System;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace MoveVN.Infrastructure.Persistence.Migrations
{
    /// <inheritdoc />
    public partial class AddLatePickupCompensationFields : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.AddColumn<DateTime>(
                name: "late_pickup_accepted_at",
                table: "Bookings",
                type: "timestamp with time zone",
                nullable: true);

            migrationBuilder.AddColumn<DateTime>(
                name: "late_pickup_compensated_at",
                table: "Bookings",
                type: "timestamp with time zone",
                nullable: true);

            migrationBuilder.AddColumn<decimal>(
                name: "late_pickup_compensation_amount",
                table: "Bookings",
                type: "numeric",
                nullable: false,
                defaultValue: 0m);

            migrationBuilder.AddColumn<decimal>(
                name: "late_pickup_compensation_hours",
                table: "Bookings",
                type: "numeric",
                nullable: false,
                defaultValue: 0m);
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropColumn(
                name: "late_pickup_accepted_at",
                table: "Bookings");

            migrationBuilder.DropColumn(
                name: "late_pickup_compensated_at",
                table: "Bookings");

            migrationBuilder.DropColumn(
                name: "late_pickup_compensation_amount",
                table: "Bookings");

            migrationBuilder.DropColumn(
                name: "late_pickup_compensation_hours",
                table: "Bookings");
        }
    }
}
