using Microsoft.EntityFrameworkCore.Infrastructure;
using Microsoft.EntityFrameworkCore.Migrations;

namespace MoveVN.Infrastructure.Persistence.Migrations;

[DbContext(typeof(AppDbContext))]
[Migration("20261204000100_AddProtectedDocumentStorage")]
public sealed class AddProtectedDocumentStorage : Migration
{
    protected override void Up(MigrationBuilder migrationBuilder)
    {
        migrationBuilder.CreateTable("DocumentAssetMigrations", columns: table => new
        {
            source_key = table.Column<string>(type: "text", nullable: false),
            reference = table.Column<string>(type: "text", nullable: false),
            asset_id = table.Column<string>(type: "text", nullable: false),
            state = table.Column<string>(type: "text", nullable: false)
        }, constraints: table => table.PrimaryKey("PK_DocumentAssetMigrations", x => x.source_key));
    }

    protected override void Down(MigrationBuilder migrationBuilder)
        => throw new NotSupportedException("Keep additive columns and use the compatible backend for rollback.");
}
