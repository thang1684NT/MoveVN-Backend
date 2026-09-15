using System;
using Microsoft.EntityFrameworkCore.Migrations;
using Npgsql.EntityFrameworkCore.PostgreSQL.Metadata;

#nullable disable

namespace MoveVN.Infrastructure.Persistence.Migrations
{
    /// <inheritdoc />
    public partial class DropUnusedVehicleForecastAndLogTables : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.Sql("""DROP TABLE IF EXISTS "AuthLogs";""");
            migrationBuilder.Sql("""DROP TABLE IF EXISTS "DisputeEvidences";""");

            migrationBuilder.DropTable(
                name: "CarDetail");

            migrationBuilder.DropTable(
                name: "DemandForecasts");

            migrationBuilder.DropTable(
                name: "MLPredictionLogs");

            migrationBuilder.DropTable(
                name: "MotorbikeDetail");
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.CreateTable(
                name: "CarDetail",
                columns: table => new
                {
                    vehicle_id = table.Column<long>(type: "bigint", nullable: false)
                        .Annotation("Npgsql:ValueGenerationStrategy", NpgsqlValueGenerationStrategy.IdentityByDefaultColumn),
                    model_variant_id = table.Column<int>(type: "integer", nullable: true)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_CarDetail", x => x.vehicle_id);
                    table.ForeignKey(
                        name: "FK_CarDetail_VehicleModelVariant_model_variant_id",
                        column: x => x.model_variant_id,
                        principalTable: "VehicleModelVariant",
                        principalColumn: "id",
                        onDelete: ReferentialAction.Restrict);
                });

            migrationBuilder.CreateTable(
                name: "DemandForecasts",
                columns: table => new
                {
                    id = table.Column<long>(type: "bigint", nullable: false)
                        .Annotation("Npgsql:ValueGenerationStrategy", NpgsqlValueGenerationStrategy.IdentityByDefaultColumn),
                    created_at = table.Column<DateTime>(type: "timestamp with time zone", nullable: false),
                    district = table.Column<string>(type: "text", nullable: false),
                    forecast_date = table.Column<DateOnly>(type: "date", nullable: false),
                    model_version = table.Column<string>(type: "text", nullable: false),
                    predicted_demand = table.Column<int>(type: "integer", nullable: false),
                    vehicle_type = table.Column<string>(type: "text", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_DemandForecasts", x => x.id);
                });

            migrationBuilder.CreateTable(
                name: "MLPredictionLogs",
                columns: table => new
                {
                    id = table.Column<long>(type: "bigint", nullable: false)
                        .Annotation("Npgsql:ValueGenerationStrategy", NpgsqlValueGenerationStrategy.IdentityByDefaultColumn),
                    booking_id = table.Column<long>(type: "bigint", nullable: false),
                    created_at = table.Column<DateTime>(type: "timestamp with time zone", nullable: false),
                    feature_snapshot = table.Column<string>(type: "text", nullable: false),
                    model_version = table.Column<string>(type: "text", nullable: false),
                    risk_score = table.Column<decimal>(type: "numeric", nullable: false),
                    top_risk_factors = table.Column<string>(type: "text", nullable: true)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_MLPredictionLogs", x => x.id);
                });

            migrationBuilder.CreateTable(
                name: "MotorbikeDetail",
                columns: table => new
                {
                    vehicle_id = table.Column<long>(type: "bigint", nullable: false)
                        .Annotation("Npgsql:ValueGenerationStrategy", NpgsqlValueGenerationStrategy.IdentityByDefaultColumn),
                    model_variant_id = table.Column<int>(type: "integer", nullable: true)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_MotorbikeDetail", x => x.vehicle_id);
                    table.ForeignKey(
                        name: "FK_MotorbikeDetail_VehicleModelVariant_model_variant_id",
                        column: x => x.model_variant_id,
                        principalTable: "VehicleModelVariant",
                        principalColumn: "id",
                        onDelete: ReferentialAction.Restrict);
                });

            migrationBuilder.CreateIndex(
                name: "IX_CarDetail_model_variant_id",
                table: "CarDetail",
                column: "model_variant_id");

            migrationBuilder.CreateIndex(
                name: "IX_MotorbikeDetail_model_variant_id",
                table: "MotorbikeDetail",
                column: "model_variant_id");
        }
    }
}
