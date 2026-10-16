using System;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace MoveVN.Infrastructure.Persistence.Migrations
{
    /// <inheritdoc />
    public partial class EnforceViolationVehicleHold : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.AddColumn<Guid>(
                name: "moderation_hold_report_id",
                table: "Vehicles",
                type: "uuid",
                nullable: true);

            migrationBuilder.CreateIndex(
                name: "IX_Vehicles_moderation_hold_report_id",
                table: "Vehicles",
                column: "moderation_hold_report_id");

            migrationBuilder.AddForeignKey(
                name: "FK_Vehicles_ViolationReports_moderation_hold_report_id",
                table: "Vehicles",
                column: "moderation_hold_report_id",
                principalTable: "ViolationReports",
                principalColumn: "id",
                onDelete: ReferentialAction.Restrict);
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropForeignKey(
                name: "FK_Vehicles_ViolationReports_moderation_hold_report_id",
                table: "Vehicles");

            migrationBuilder.DropIndex(
                name: "IX_Vehicles_moderation_hold_report_id",
                table: "Vehicles");

            migrationBuilder.DropColumn(
                name: "moderation_hold_report_id",
                table: "Vehicles");
        }
    }
}
