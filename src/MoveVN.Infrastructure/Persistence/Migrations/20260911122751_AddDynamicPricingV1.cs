using System;
using Microsoft.EntityFrameworkCore.Migrations;
using Npgsql.EntityFrameworkCore.PostgreSQL.Metadata;

#nullable disable

namespace MoveVN.Infrastructure.Persistence.Migrations
{
    /// <inheritdoc />
    public partial class AddDynamicPricingV1 : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.AddColumn<decimal>(
                name: "adjustment_percent",
                table: "PricingRules",
                type: "numeric",
                nullable: false,
                defaultValue: 0m);

            migrationBuilder.AddColumn<string>(
                name: "category",
                table: "PricingRules",
                type: "text",
                nullable: false,
                defaultValue: "Holiday");

            migrationBuilder.Sql("""
                UPDATE "PricingRules"
                SET category = CASE
                    WHEN lower(name) LIKE '%tet%' OR lower(name) LIKE '%tết%' THEN 'Tet'
                    WHEN lower(name) LIKE '%event%' OR lower(name) LIKE '%sự kiện%' THEN 'SpecialEvent'
                    ELSE 'Holiday'
                END,
                adjustment_percent = ROUND((COALESCE(multiplier, 1) - 1) * 100, 2);
                """);

            migrationBuilder.CreateTable(
                name: "BookingPricingDetails",
                columns: table => new
                {
                    id = table.Column<long>(type: "bigint", nullable: false)
                        .Annotation("Npgsql:ValueGenerationStrategy", NpgsqlValueGenerationStrategy.IdentityByDefaultColumn),
                    booking_id = table.Column<long>(type: "bigint", nullable: false),
                    rental_date = table.Column<DateOnly>(type: "date", nullable: false),
                    base_price = table.Column<decimal>(type: "numeric", nullable: false),
                    date_adjustment = table.Column<decimal>(type: "numeric", nullable: false),
                    demand_rate = table.Column<decimal>(type: "numeric", nullable: false),
                    demand_adjustment = table.Column<decimal>(type: "numeric", nullable: false),
                    idle_days = table.Column<int>(type: "integer", nullable: false),
                    idle_adjustment = table.Column<decimal>(type: "numeric", nullable: false),
                    total_adjustment = table.Column<decimal>(type: "numeric", nullable: false),
                    final_multiplier = table.Column<decimal>(type: "numeric", nullable: false),
                    final_daily_price = table.Column<decimal>(type: "numeric", nullable: false),
                    applied_rule_names = table.Column<string>(type: "jsonb", nullable: false),
                    created_at = table.Column<DateTime>(type: "timestamp with time zone", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_BookingPricingDetails", x => x.id);
                    table.ForeignKey(
                        name: "FK_BookingPricingDetails_Bookings_booking_id",
                        column: x => x.booking_id,
                        principalTable: "Bookings",
                        principalColumn: "id",
                        onDelete: ReferentialAction.Cascade);
                });

            migrationBuilder.CreateIndex(
                name: "IX_Vehicles_area_id_vehicle_type_status",
                table: "Vehicles",
                columns: new[] { "area_id", "vehicle_type", "status" });

            migrationBuilder.CreateIndex(
                name: "IX_PricingRules_start_date_end_date_is_active_pricing_region_id",
                table: "PricingRules",
                columns: new[] { "start_date", "end_date", "is_active", "pricing_region_id" });

            migrationBuilder.CreateIndex(
                name: "IX_Bookings_vehicle_id_start_date_end_date_status",
                table: "Bookings",
                columns: new[] { "vehicle_id", "start_date", "end_date", "status" });

            migrationBuilder.CreateIndex(
                name: "IX_BookingPricingDetails_booking_id_rental_date",
                table: "BookingPricingDetails",
                columns: new[] { "booking_id", "rental_date" },
                unique: true);
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropTable(
                name: "BookingPricingDetails");

            migrationBuilder.DropIndex(
                name: "IX_Vehicles_area_id_vehicle_type_status",
                table: "Vehicles");

            migrationBuilder.DropIndex(
                name: "IX_PricingRules_start_date_end_date_is_active_pricing_region_id",
                table: "PricingRules");

            migrationBuilder.DropIndex(
                name: "IX_Bookings_vehicle_id_start_date_end_date_status",
                table: "Bookings");

            migrationBuilder.DropColumn(
                name: "adjustment_percent",
                table: "PricingRules");

            migrationBuilder.DropColumn(
                name: "category",
                table: "PricingRules");
        }
    }
}
