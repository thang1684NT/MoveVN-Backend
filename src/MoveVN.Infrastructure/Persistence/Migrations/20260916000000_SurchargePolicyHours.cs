using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace MoveVN.Infrastructure.Persistence.Migrations
{
    /// <inheritdoc />
    public partial class SurchargePolicyHours : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.AddColumn<decimal>(
                name: "late_grace_hours",
                table: "vehicle_surcharge_policies",
                type: "numeric",
                nullable: true);

            migrationBuilder.AddColumn<decimal>(
                name: "late_day_threshold_hours",
                table: "vehicle_surcharge_policies",
                type: "numeric",
                nullable: true);

            migrationBuilder.AddColumn<decimal>(
                name: "late_grace_hours",
                table: "booking_surcharge_terms",
                type: "numeric",
                nullable: true);

            migrationBuilder.AddColumn<decimal>(
                name: "late_day_threshold_hours",
                table: "booking_surcharge_terms",
                type: "numeric",
                nullable: true);

            // Quy đổi dữ liệu cũ (phút) sang giờ.
            migrationBuilder.Sql(@"UPDATE ""vehicle_surcharge_policies"" SET ""late_grace_hours"" = ROUND(""late_grace_minutes"" / 60.0, 2) WHERE ""late_grace_minutes"" IS NOT NULL;");
            migrationBuilder.Sql(@"UPDATE ""vehicle_surcharge_policies"" SET ""late_day_threshold_hours"" = ROUND(""late_day_threshold_minutes"" / 60.0, 2) WHERE ""late_day_threshold_minutes"" IS NOT NULL;");
            migrationBuilder.Sql(@"UPDATE ""booking_surcharge_terms"" SET ""late_grace_hours"" = ROUND(""late_grace_minutes"" / 60.0, 2) WHERE ""late_grace_minutes"" IS NOT NULL;");
            migrationBuilder.Sql(@"UPDATE ""booking_surcharge_terms"" SET ""late_day_threshold_hours"" = ROUND(""late_day_threshold_minutes"" / 60.0, 2) WHERE ""late_day_threshold_minutes"" IS NOT NULL;");

            migrationBuilder.DropColumn(name: "late_grace_minutes", table: "vehicle_surcharge_policies");
            migrationBuilder.DropColumn(name: "late_day_threshold_minutes", table: "vehicle_surcharge_policies");
            migrationBuilder.DropColumn(name: "late_grace_minutes", table: "booking_surcharge_terms");
            migrationBuilder.DropColumn(name: "late_day_threshold_minutes", table: "booking_surcharge_terms");
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.AddColumn<int>(
                name: "late_grace_minutes",
                table: "vehicle_surcharge_policies",
                type: "integer",
                nullable: true);

            migrationBuilder.AddColumn<int>(
                name: "late_day_threshold_minutes",
                table: "vehicle_surcharge_policies",
                type: "integer",
                nullable: true);

            migrationBuilder.AddColumn<int>(
                name: "late_grace_minutes",
                table: "booking_surcharge_terms",
                type: "integer",
                nullable: true);

            migrationBuilder.AddColumn<int>(
                name: "late_day_threshold_minutes",
                table: "booking_surcharge_terms",
                type: "integer",
                nullable: true);

            migrationBuilder.Sql(@"UPDATE ""vehicle_surcharge_policies"" SET ""late_grace_minutes"" = ROUND(""late_grace_hours"" * 60) WHERE ""late_grace_hours"" IS NOT NULL;");
            migrationBuilder.Sql(@"UPDATE ""vehicle_surcharge_policies"" SET ""late_day_threshold_minutes"" = ROUND(""late_day_threshold_hours"" * 60) WHERE ""late_day_threshold_hours"" IS NOT NULL;");
            migrationBuilder.Sql(@"UPDATE ""booking_surcharge_terms"" SET ""late_grace_minutes"" = ROUND(""late_grace_hours"" * 60) WHERE ""late_grace_hours"" IS NOT NULL;");
            migrationBuilder.Sql(@"UPDATE ""booking_surcharge_terms"" SET ""late_day_threshold_minutes"" = ROUND(""late_day_threshold_hours"" * 60) WHERE ""late_day_threshold_hours"" IS NOT NULL;");

            migrationBuilder.DropColumn(name: "late_grace_hours", table: "vehicle_surcharge_policies");
            migrationBuilder.DropColumn(name: "late_day_threshold_hours", table: "vehicle_surcharge_policies");
            migrationBuilder.DropColumn(name: "late_grace_hours", table: "booking_surcharge_terms");
            migrationBuilder.DropColumn(name: "late_day_threshold_hours", table: "booking_surcharge_terms");
        }
    }
}
