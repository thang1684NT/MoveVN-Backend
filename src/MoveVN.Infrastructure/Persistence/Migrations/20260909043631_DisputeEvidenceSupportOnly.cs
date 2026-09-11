using System;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace MoveVN.Infrastructure.Persistence.Migrations
{
    /// <inheritdoc />
    public partial class DisputeEvidenceSupportOnly : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.AlterColumn<string>(
                name: "settlement_method",
                table: "Disputes",
                type: "text",
                nullable: false,
                defaultValue: "ExternalOnly",
                oldClrType: typeof(string),
                oldType: "text",
                oldDefaultValue: "DepositThenExternal");

            migrationBuilder.AddColumn<bool>(
                name: "admin_managed",
                table: "Disputes",
                type: "boolean",
                nullable: false,
                defaultValue: false);

            migrationBuilder.AddColumn<bool>(
                name: "customer_accepted",
                table: "Disputes",
                type: "boolean",
                nullable: false,
                defaultValue: false);

            migrationBuilder.AddColumn<DateTime>(
                name: "customer_accepted_at",
                table: "Disputes",
                type: "timestamp with time zone",
                nullable: true);

            migrationBuilder.AddColumn<bool>(
                name: "owner_accepted",
                table: "Disputes",
                type: "boolean",
                nullable: false,
                defaultValue: false);

            migrationBuilder.AddColumn<DateTime>(
                name: "owner_accepted_at",
                table: "Disputes",
                type: "timestamp with time zone",
                nullable: true);

            migrationBuilder.AddColumn<string>(
                name: "payment_adjustment_note",
                table: "Disputes",
                type: "text",
                nullable: true);

            migrationBuilder.AddColumn<string>(
                name: "payment_scope",
                table: "Disputes",
                type: "text",
                nullable: true);
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropColumn(
                name: "admin_managed",
                table: "Disputes");

            migrationBuilder.DropColumn(
                name: "customer_accepted",
                table: "Disputes");

            migrationBuilder.DropColumn(
                name: "customer_accepted_at",
                table: "Disputes");

            migrationBuilder.DropColumn(
                name: "owner_accepted",
                table: "Disputes");

            migrationBuilder.DropColumn(
                name: "owner_accepted_at",
                table: "Disputes");

            migrationBuilder.DropColumn(
                name: "payment_adjustment_note",
                table: "Disputes");

            migrationBuilder.DropColumn(
                name: "payment_scope",
                table: "Disputes");

            migrationBuilder.AlterColumn<string>(
                name: "settlement_method",
                table: "Disputes",
                type: "text",
                nullable: false,
                defaultValue: "DepositThenExternal",
                oldClrType: typeof(string),
                oldType: "text",
                oldDefaultValue: "ExternalOnly");
        }
    }
}
