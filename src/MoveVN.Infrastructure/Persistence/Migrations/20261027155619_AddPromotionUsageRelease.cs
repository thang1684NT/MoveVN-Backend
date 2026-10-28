using System;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace MoveVN.Infrastructure.Persistence.Migrations
{
    /// <inheritdoc />
    public partial class AddPromotionUsageRelease : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.AddColumn<bool>(
                name: "is_released",
                table: "PromotionUsages",
                type: "boolean",
                nullable: false,
                defaultValue: false);

            migrationBuilder.AddColumn<string>(
                name: "release_reason",
                table: "PromotionUsages",
                type: "character varying(200)",
                maxLength: 200,
                nullable: true);

            migrationBuilder.AddColumn<DateTime>(
                name: "released_at",
                table: "PromotionUsages",
                type: "timestamp with time zone",
                nullable: true);

            migrationBuilder.CreateIndex(
                name: "IX_PromotionUsages_booking_id_is_released",
                table: "PromotionUsages",
                columns: new[] { "booking_id", "is_released" });

            migrationBuilder.CreateIndex(
                name: "IX_PromotionUsages_promotion_id_user_id",
                table: "PromotionUsages",
                columns: new[] { "promotion_id", "user_id" });
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropIndex(
                name: "IX_PromotionUsages_booking_id_is_released",
                table: "PromotionUsages");

            migrationBuilder.DropIndex(
                name: "IX_PromotionUsages_promotion_id_user_id",
                table: "PromotionUsages");

            migrationBuilder.DropColumn(
                name: "is_released",
                table: "PromotionUsages");

            migrationBuilder.DropColumn(
                name: "release_reason",
                table: "PromotionUsages");

            migrationBuilder.DropColumn(
                name: "released_at",
                table: "PromotionUsages");
        }
    }
}
