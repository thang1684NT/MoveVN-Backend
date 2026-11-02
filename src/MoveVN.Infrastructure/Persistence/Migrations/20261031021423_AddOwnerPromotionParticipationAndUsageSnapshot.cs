using System;
using Microsoft.EntityFrameworkCore.Migrations;
using Npgsql.EntityFrameworkCore.PostgreSQL.Metadata;

#nullable disable

namespace MoveVN.Infrastructure.Persistence.Migrations
{
    /// <summary>
    /// Additive owner opt-in storage plus the immutable sponsorship snapshot on
    /// PromotionUsages. No existing table, row or promotion status is rewritten.
    ///
    /// Note: the previous migration in this repository
    /// (AddBookingSecurityDepositAmount) ships without a .Designer file, so EF
    /// could not reconstruct the prior snapshot when this migration was
    /// scaffolded. The Up/Down bodies below were therefore reduced by hand to the
    /// intended additive delta; the .Designer and ModelSnapshot keep the full
    /// current model so future scaffolding stays correct.
    /// </summary>
    public partial class AddOwnerPromotionParticipationAndUsageSnapshot : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.AddColumn<long>(
                name: "promotion_owner_id",
                table: "PromotionUsages",
                type: "bigint",
                nullable: true);

            migrationBuilder.AddColumn<string>(
                name: "who_bears",
                table: "PromotionUsages",
                type: "character varying(16)",
                maxLength: 16,
                nullable: true);

            migrationBuilder.CreateTable(
                name: "OwnerPromotionParticipations",
                columns: table => new
                {
                    id = table.Column<long>(type: "bigint", nullable: false)
                        .Annotation("Npgsql:ValueGenerationStrategy", NpgsqlValueGenerationStrategy.IdentityByDefaultColumn),
                    promotion_id = table.Column<long>(type: "bigint", nullable: false),
                    owner_id = table.Column<long>(type: "bigint", nullable: false),
                    status = table.Column<string>(type: "character varying(16)", maxLength: 16, nullable: false),
                    accepted_at = table.Column<DateTime>(type: "timestamp with time zone", nullable: true),
                    rejected_at = table.Column<DateTime>(type: "timestamp with time zone", nullable: true),
                    withdrawn_at = table.Column<DateTime>(type: "timestamp with time zone", nullable: true),
                    created_at = table.Column<DateTime>(type: "timestamp with time zone", nullable: false),
                    updated_at = table.Column<DateTime>(type: "timestamp with time zone", nullable: false),
                    version = table.Column<int>(type: "integer", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_OwnerPromotionParticipations", x => x.id);
                    table.ForeignKey(
                        name: "FK_OwnerPromotionParticipations_Promotions_promotion_id",
                        column: x => x.promotion_id,
                        principalTable: "Promotions",
                        principalColumn: "id",
                        onDelete: ReferentialAction.Cascade);
                    table.ForeignKey(
                        name: "FK_OwnerPromotionParticipations_Users_owner_id",
                        column: x => x.owner_id,
                        principalTable: "Users",
                        principalColumn: "id",
                        onDelete: ReferentialAction.Restrict);
                });

            migrationBuilder.CreateIndex(
                name: "IX_OwnerPromotionParticipations_owner_id_status",
                table: "OwnerPromotionParticipations",
                columns: new[] { "owner_id", "status" });

            migrationBuilder.CreateIndex(
                name: "IX_OwnerPromotionParticipations_promotion_id_owner_id",
                table: "OwnerPromotionParticipations",
                columns: new[] { "promotion_id", "owner_id" },
                unique: true);
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropTable(
                name: "OwnerPromotionParticipations");

            migrationBuilder.DropColumn(
                name: "promotion_owner_id",
                table: "PromotionUsages");

            migrationBuilder.DropColumn(
                name: "who_bears",
                table: "PromotionUsages");
        }
    }
}
