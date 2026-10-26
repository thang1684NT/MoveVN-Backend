using System;
using Microsoft.EntityFrameworkCore.Migrations;
using Npgsql.EntityFrameworkCore.PostgreSQL.Metadata;

#nullable disable

namespace MoveVN.Infrastructure.Persistence.Migrations
{
    /// <inheritdoc />
    public partial class AddVehicleAvailabilityAlerts : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.CreateTable(
                name: "VehicleAvailabilityAlerts",
                columns: table => new
                {
                    id = table.Column<long>(type: "bigint", nullable: false)
                        .Annotation("Npgsql:ValueGenerationStrategy", NpgsqlValueGenerationStrategy.IdentityByDefaultColumn),
                    user_id = table.Column<long>(type: "bigint", nullable: false),
                    vehicle_id = table.Column<long>(type: "bigint", nullable: false),
                    start_date = table.Column<DateTime>(type: "timestamp with time zone", nullable: false),
                    end_date = table.Column<DateTime>(type: "timestamp with time zone", nullable: false),
                    status = table.Column<string>(type: "character varying(20)", maxLength: 20, nullable: false),
                    created_at = table.Column<DateTime>(type: "timestamp with time zone", nullable: false),
                    closed_at = table.Column<DateTime>(type: "timestamp with time zone", nullable: true)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_VehicleAvailabilityAlerts", x => x.id);
                    table.CheckConstraint("CK_AvailabilityAlert_Period", "end_date > start_date");
                    table.CheckConstraint("CK_AvailabilityAlert_Status", "status IN ('Active', 'Notified', 'Cancelled', 'Expired', 'Booked')");
                    table.ForeignKey(
                        name: "FK_VehicleAvailabilityAlerts_Users_user_id",
                        column: x => x.user_id,
                        principalTable: "Users",
                        principalColumn: "id",
                        onDelete: ReferentialAction.Cascade);
                    table.ForeignKey(
                        name: "FK_VehicleAvailabilityAlerts_Vehicles_vehicle_id",
                        column: x => x.vehicle_id,
                        principalTable: "Vehicles",
                        principalColumn: "id",
                        onDelete: ReferentialAction.Cascade);
                });

            migrationBuilder.CreateIndex(
                name: "IX_VehicleAvailabilityAlerts_status_id",
                table: "VehicleAvailabilityAlerts",
                columns: new[] { "status", "id" });

            migrationBuilder.CreateIndex(
                name: "IX_VehicleAvailabilityAlerts_user_id_created_at",
                table: "VehicleAvailabilityAlerts",
                columns: new[] { "user_id", "created_at" });

            migrationBuilder.CreateIndex(
                name: "IX_VehicleAvailabilityAlerts_user_id_vehicle_id_start_date_end~",
                table: "VehicleAvailabilityAlerts",
                columns: new[] { "user_id", "vehicle_id", "start_date", "end_date" },
                unique: true,
                filter: "status = 'Active'");

            migrationBuilder.CreateIndex(
                name: "IX_VehicleAvailabilityAlerts_vehicle_id",
                table: "VehicleAvailabilityAlerts",
                column: "vehicle_id");
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropTable(
                name: "VehicleAvailabilityAlerts");
        }
    }
}
