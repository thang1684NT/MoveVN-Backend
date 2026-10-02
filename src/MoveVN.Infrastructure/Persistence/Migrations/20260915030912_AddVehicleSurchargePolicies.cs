using System;
using Microsoft.EntityFrameworkCore.Migrations;
using Npgsql.EntityFrameworkCore.PostgreSQL.Metadata;

#nullable disable

namespace MoveVN.Infrastructure.Persistence.Migrations
{
    /// <inheritdoc />
    public partial class AddVehicleSurchargePolicies : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.CreateTable(
                name: "vehicle_surcharge_policies",
                columns: table => new
                {
                    id = table.Column<long>(type: "bigint", nullable: false)
                        .Annotation("Npgsql:ValueGenerationStrategy", NpgsqlValueGenerationStrategy.IdentityByDefaultColumn),
                    vehicle_id = table.Column<long>(type: "bigint", nullable: false),
                    fee_type = table.Column<string>(type: "text", nullable: false),
                    name = table.Column<string>(type: "text", nullable: false),
                    description = table.Column<string>(type: "text", nullable: true),
                    calculation_method = table.Column<string>(type: "text", nullable: false),
                    unit_price = table.Column<decimal>(type: "numeric", nullable: false),
                    included_km = table.Column<int>(type: "integer", nullable: true),
                    allowance_scope = table.Column<string>(type: "text", nullable: true),
                    late_grace_minutes = table.Column<int>(type: "integer", nullable: true),
                    late_day_threshold_minutes = table.Column<int>(type: "integer", nullable: true),
                    late_daily_rate = table.Column<decimal>(type: "numeric", nullable: true),
                    max_amount = table.Column<decimal>(type: "numeric", nullable: true),
                    is_active = table.Column<bool>(type: "boolean", nullable: false),
                    created_at = table.Column<DateTime>(type: "timestamp with time zone", nullable: false),
                    updated_at = table.Column<DateTime>(type: "timestamp with time zone", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_vehicle_surcharge_policies", x => x.id);
                    table.ForeignKey(
                        name: "FK_vehicle_surcharge_policies_Vehicles_vehicle_id",
                        column: x => x.vehicle_id,
                        principalTable: "Vehicles",
                        principalColumn: "id",
                        onDelete: ReferentialAction.Cascade);
                });

            migrationBuilder.CreateTable(
                name: "booking_surcharge_terms",
                columns: table => new
                {
                    id = table.Column<long>(type: "bigint", nullable: false)
                        .Annotation("Npgsql:ValueGenerationStrategy", NpgsqlValueGenerationStrategy.IdentityByDefaultColumn),
                    booking_id = table.Column<long>(type: "bigint", nullable: false),
                    vehicle_id = table.Column<long>(type: "bigint", nullable: false),
                    vehicle_surcharge_policy_id = table.Column<long>(type: "bigint", nullable: true),
                    fee_type = table.Column<string>(type: "text", nullable: false),
                    name = table.Column<string>(type: "text", nullable: false),
                    description = table.Column<string>(type: "text", nullable: true),
                    calculation_method = table.Column<string>(type: "text", nullable: false),
                    unit_price = table.Column<decimal>(type: "numeric", nullable: false),
                    included_km = table.Column<int>(type: "integer", nullable: true),
                    allowance_scope = table.Column<string>(type: "text", nullable: true),
                    late_grace_minutes = table.Column<int>(type: "integer", nullable: true),
                    late_day_threshold_minutes = table.Column<int>(type: "integer", nullable: true),
                    late_daily_rate = table.Column<decimal>(type: "numeric", nullable: true),
                    max_amount = table.Column<decimal>(type: "numeric", nullable: true),
                    created_at = table.Column<DateTime>(type: "timestamp with time zone", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_booking_surcharge_terms", x => x.id);
                    table.ForeignKey(
                        name: "FK_booking_surcharge_terms_Bookings_booking_id",
                        column: x => x.booking_id,
                        principalTable: "Bookings",
                        principalColumn: "id",
                        onDelete: ReferentialAction.Cascade);
                    table.ForeignKey(
                        name: "FK_booking_surcharge_terms_Vehicles_vehicle_id",
                        column: x => x.vehicle_id,
                        principalTable: "Vehicles",
                        principalColumn: "id",
                        onDelete: ReferentialAction.Restrict);
                    table.ForeignKey(
                        name: "FK_booking_surcharge_terms_vehicle_surcharge_policies_vehicle_~",
                        column: x => x.vehicle_surcharge_policy_id,
                        principalTable: "vehicle_surcharge_policies",
                        principalColumn: "id",
                        onDelete: ReferentialAction.SetNull);
                });

            migrationBuilder.CreateTable(
                name: "booking_surcharges",
                columns: table => new
                {
                    id = table.Column<long>(type: "bigint", nullable: false)
                        .Annotation("Npgsql:ValueGenerationStrategy", NpgsqlValueGenerationStrategy.IdentityByDefaultColumn),
                    booking_id = table.Column<long>(type: "bigint", nullable: false),
                    booking_surcharge_term_id = table.Column<long>(type: "bigint", nullable: false),
                    fee_type = table.Column<string>(type: "text", nullable: false),
                    name = table.Column<string>(type: "text", nullable: false),
                    description = table.Column<string>(type: "text", nullable: true),
                    calculation_method = table.Column<string>(type: "text", nullable: false),
                    unit_price = table.Column<decimal>(type: "numeric", nullable: false),
                    quantity = table.Column<decimal>(type: "numeric", nullable: false),
                    amount = table.Column<decimal>(type: "numeric", nullable: false),
                    max_amount = table.Column<decimal>(type: "numeric", nullable: true),
                    status = table.Column<string>(type: "text", nullable: false),
                    created_by = table.Column<long>(type: "bigint", nullable: true),
                    created_at = table.Column<DateTime>(type: "timestamp with time zone", nullable: false),
                    updated_at = table.Column<DateTime>(type: "timestamp with time zone", nullable: false),
                    evidence_note = table.Column<string>(type: "text", nullable: true),
                    evidence_image_urls_json = table.Column<string>(type: "jsonb", nullable: true)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_booking_surcharges", x => x.id);
                    table.ForeignKey(
                        name: "FK_booking_surcharges_Bookings_booking_id",
                        column: x => x.booking_id,
                        principalTable: "Bookings",
                        principalColumn: "id",
                        onDelete: ReferentialAction.Cascade);
                    table.ForeignKey(
                        name: "FK_booking_surcharges_booking_surcharge_terms_booking_surcharg~",
                        column: x => x.booking_surcharge_term_id,
                        principalTable: "booking_surcharge_terms",
                        principalColumn: "id",
                        onDelete: ReferentialAction.Restrict);
                });

            migrationBuilder.CreateIndex(
                name: "IX_booking_surcharge_terms_booking_id",
                table: "booking_surcharge_terms",
                column: "booking_id");

            migrationBuilder.CreateIndex(
                name: "IX_booking_surcharge_terms_vehicle_id",
                table: "booking_surcharge_terms",
                column: "vehicle_id");

            migrationBuilder.CreateIndex(
                name: "IX_booking_surcharge_terms_vehicle_surcharge_policy_id",
                table: "booking_surcharge_terms",
                column: "vehicle_surcharge_policy_id");

            migrationBuilder.CreateIndex(
                name: "IX_booking_surcharges_booking_id",
                table: "booking_surcharges",
                column: "booking_id");

            migrationBuilder.CreateIndex(
                name: "IX_booking_surcharges_booking_id_status",
                table: "booking_surcharges",
                columns: new[] { "booking_id", "status" });

            migrationBuilder.CreateIndex(
                name: "IX_booking_surcharges_booking_surcharge_term_id",
                table: "booking_surcharges",
                column: "booking_surcharge_term_id");

            migrationBuilder.CreateIndex(
                name: "IX_vehicle_surcharge_policies_vehicle_id_is_active",
                table: "vehicle_surcharge_policies",
                columns: new[] { "vehicle_id", "is_active" });
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropTable(
                name: "booking_surcharges");

            migrationBuilder.DropTable(
                name: "booking_surcharge_terms");

            migrationBuilder.DropTable(
                name: "vehicle_surcharge_policies");
        }
    }
}
