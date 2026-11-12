using System;
using Microsoft.EntityFrameworkCore.Migrations;
using Npgsql.EntityFrameworkCore.PostgreSQL.Metadata;

#nullable disable

namespace MoveVN.Infrastructure.Persistence.Migrations
{
    /// <inheritdoc />
    public partial class AddEmailAccounts : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.AddColumn<long>(
                name: "email_account_id",
                table: "EmailLogs",
                type: "bigint",
                nullable: true);

            migrationBuilder.CreateTable(
                name: "EmailAccounts",
                columns: table => new
                {
                    id = table.Column<long>(type: "bigint", nullable: false)
                        .Annotation("Npgsql:ValueGenerationStrategy", NpgsqlValueGenerationStrategy.IdentityByDefaultColumn),
                    code = table.Column<string>(type: "character varying(50)", maxLength: 50, nullable: false),
                    display_name = table.Column<string>(type: "character varying(150)", maxLength: 150, nullable: false),
                    from_email = table.Column<string>(type: "character varying(320)", maxLength: 320, nullable: false),
                    from_name = table.Column<string>(type: "character varying(200)", maxLength: 200, nullable: false),
                    reply_to_email = table.Column<string>(type: "character varying(320)", maxLength: 320, nullable: true),
                    smtp_host = table.Column<string>(type: "character varying(255)", maxLength: 255, nullable: false),
                    smtp_port = table.Column<int>(type: "integer", nullable: false),
                    enable_ssl = table.Column<bool>(type: "boolean", nullable: false),
                    smtp_username = table.Column<string>(type: "character varying(320)", maxLength: 320, nullable: true),
                    smtp_password_encrypted = table.Column<string>(type: "text", nullable: true),
                    daily_quota = table.Column<int>(type: "integer", nullable: false),
                    sent_today = table.Column<int>(type: "integer", nullable: false),
                    quota_reset_at = table.Column<DateTime>(type: "timestamp with time zone", nullable: false),
                    is_active = table.Column<bool>(type: "boolean", nullable: false),
                    last_tested_at = table.Column<DateTime>(type: "timestamp with time zone", nullable: true),
                    last_test_result = table.Column<string>(type: "character varying(500)", maxLength: 500, nullable: true),
                    created_at = table.Column<DateTime>(type: "timestamp with time zone", nullable: false),
                    updated_at = table.Column<DateTime>(type: "timestamp with time zone", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_EmailAccounts", x => x.id);
                });

            migrationBuilder.CreateTable(
                name: "EmailRoutingRules",
                columns: table => new
                {
                    id = table.Column<long>(type: "bigint", nullable: false)
                        .Annotation("Npgsql:ValueGenerationStrategy", NpgsqlValueGenerationStrategy.IdentityByDefaultColumn),
                    email_type = table.Column<string>(type: "character varying(50)", maxLength: 50, nullable: false),
                    primary_email_account_id = table.Column<long>(type: "bigint", nullable: true),
                    fallback_email_account_id = table.Column<long>(type: "bigint", nullable: true),
                    updated_at = table.Column<DateTime>(type: "timestamp with time zone", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_EmailRoutingRules", x => x.id);
                    table.ForeignKey(
                        name: "FK_EmailRoutingRules_EmailAccounts_fallback_email_account_id",
                        column: x => x.fallback_email_account_id,
                        principalTable: "EmailAccounts",
                        principalColumn: "id",
                        onDelete: ReferentialAction.Restrict);
                    table.ForeignKey(
                        name: "FK_EmailRoutingRules_EmailAccounts_primary_email_account_id",
                        column: x => x.primary_email_account_id,
                        principalTable: "EmailAccounts",
                        principalColumn: "id",
                        onDelete: ReferentialAction.Restrict);
                });

            migrationBuilder.CreateIndex(
                name: "IX_EmailLogs_email_account_id",
                table: "EmailLogs",
                column: "email_account_id");

            migrationBuilder.CreateIndex(
                name: "IX_EmailAccounts_code",
                table: "EmailAccounts",
                column: "code",
                unique: true);

            migrationBuilder.CreateIndex(
                name: "IX_EmailRoutingRules_email_type",
                table: "EmailRoutingRules",
                column: "email_type",
                unique: true);

            migrationBuilder.CreateIndex(
                name: "IX_EmailRoutingRules_fallback_email_account_id",
                table: "EmailRoutingRules",
                column: "fallback_email_account_id");

            migrationBuilder.CreateIndex(
                name: "IX_EmailRoutingRules_primary_email_account_id",
                table: "EmailRoutingRules",
                column: "primary_email_account_id");

            migrationBuilder.AddForeignKey(
                name: "FK_EmailLogs_EmailAccounts_email_account_id",
                table: "EmailLogs",
                column: "email_account_id",
                principalTable: "EmailAccounts",
                principalColumn: "id",
                onDelete: ReferentialAction.SetNull);
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropForeignKey(
                name: "FK_EmailLogs_EmailAccounts_email_account_id",
                table: "EmailLogs");

            migrationBuilder.DropTable(
                name: "EmailRoutingRules");

            migrationBuilder.DropTable(
                name: "EmailAccounts");

            migrationBuilder.DropIndex(
                name: "IX_EmailLogs_email_account_id",
                table: "EmailLogs");

            migrationBuilder.DropColumn(
                name: "email_account_id",
                table: "EmailLogs");
        }
    }
}
