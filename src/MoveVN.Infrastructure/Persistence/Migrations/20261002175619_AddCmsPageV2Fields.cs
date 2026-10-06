using System;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace MoveVN.Infrastructure.Persistence.Migrations
{
    /// <inheritdoc />
    public partial class AddCmsPageV2Fields : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.AddColumn<string>(
                name: "banner_image_public_id",
                table: "CmsPages",
                type: "text",
                nullable: true);

            migrationBuilder.AddColumn<string>(
                name: "banner_image_url",
                table: "CmsPages",
                type: "text",
                nullable: true);

            migrationBuilder.AddColumn<string>(
                name: "category",
                table: "CmsPages",
                type: "character varying(50)",
                maxLength: 50,
                nullable: true);

            migrationBuilder.AddColumn<string>(
                name: "content_type",
                table: "CmsPages",
                type: "character varying(20)",
                maxLength: 20,
                nullable: true);

            migrationBuilder.AddColumn<string>(
                name: "description",
                table: "CmsPages",
                type: "text",
                nullable: true);

            migrationBuilder.AddColumn<int>(
                name: "display_order",
                table: "CmsPages",
                type: "integer",
                nullable: false,
                defaultValue: 0);

            migrationBuilder.AddColumn<DateTime>(
                name: "published_at",
                table: "CmsPages",
                type: "timestamp with time zone",
                nullable: true);

            migrationBuilder.AddColumn<string>(
                name: "status",
                table: "CmsPages",
                type: "character varying(20)",
                maxLength: 20,
                nullable: false,
                defaultValue: "PUBLISHED");

            migrationBuilder.Sql("""
                UPDATE "CmsPages" SET "display_order" = "id" * 10;
                UPDATE "CmsPages" SET "status" = CASE WHEN "is_active" THEN 'PUBLISHED' ELSE 'DRAFT' END;
                UPDATE "CmsPages" SET "content_type" = 'POLICY';
                UPDATE "CmsPages" SET "category" = CASE WHEN "slug" = 'terms-of-service' THEN 'REGULATION' ELSE 'POLICY' END;
                UPDATE "CmsPages" SET "published_at" = "updated_at" WHERE "is_active";
                """);

            migrationBuilder.CreateIndex(
                name: "IX_CmsPages_slug",
                table: "CmsPages",
                column: "slug",
                unique: true);
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropIndex(
                name: "IX_CmsPages_slug",
                table: "CmsPages");

            migrationBuilder.DropColumn(
                name: "banner_image_public_id",
                table: "CmsPages");

            migrationBuilder.DropColumn(
                name: "banner_image_url",
                table: "CmsPages");

            migrationBuilder.DropColumn(
                name: "category",
                table: "CmsPages");

            migrationBuilder.DropColumn(
                name: "content_type",
                table: "CmsPages");

            migrationBuilder.DropColumn(
                name: "description",
                table: "CmsPages");

            migrationBuilder.DropColumn(
                name: "display_order",
                table: "CmsPages");

            migrationBuilder.DropColumn(
                name: "published_at",
                table: "CmsPages");

            migrationBuilder.DropColumn(
                name: "status",
                table: "CmsPages");
        }
    }
}
