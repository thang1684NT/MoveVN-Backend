using System;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace MoveVN.Infrastructure.Persistence.Migrations
{
    /// <inheritdoc />
    public partial class AddContractLifecycleFieldsAndOtpEntityIdAndCustomerVerifiedFullName : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.AddColumn<long>(
                name: "entity_id",
                table: "OtpCodes",
                type: "bigint",
                nullable: true);

            migrationBuilder.AddColumn<string>(
                name: "verified_full_name",
                table: "CustomerProfiles",
                type: "text",
                nullable: true);

            migrationBuilder.AddColumn<string>(
                name: "cancel_reason",
                table: "Contracts",
                type: "text",
                nullable: true);

            migrationBuilder.AddColumn<DateTime>(
                name: "cancelled_at",
                table: "Contracts",
                type: "timestamp with time zone",
                nullable: true);

            migrationBuilder.AddColumn<long>(
                name: "cancelled_by",
                table: "Contracts",
                type: "bigint",
                nullable: true);

            migrationBuilder.AddColumn<DateTime>(
                name: "completed_at",
                table: "Contracts",
                type: "timestamp with time zone",
                nullable: true);

            migrationBuilder.AddColumn<long>(
                name: "completed_by",
                table: "Contracts",
                type: "bigint",
                nullable: true);

            migrationBuilder.AddColumn<string>(
                name: "customer_signed_by_ip",
                table: "Contracts",
                type: "text",
                nullable: true);

            migrationBuilder.AddColumn<string>(
                name: "owner_signed_by_ip",
                table: "Contracts",
                type: "text",
                nullable: true);
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropColumn(
                name: "entity_id",
                table: "OtpCodes");

            migrationBuilder.DropColumn(
                name: "verified_full_name",
                table: "CustomerProfiles");

            migrationBuilder.DropColumn(
                name: "cancel_reason",
                table: "Contracts");

            migrationBuilder.DropColumn(
                name: "cancelled_at",
                table: "Contracts");

            migrationBuilder.DropColumn(
                name: "cancelled_by",
                table: "Contracts");

            migrationBuilder.DropColumn(
                name: "completed_at",
                table: "Contracts");

            migrationBuilder.DropColumn(
                name: "completed_by",
                table: "Contracts");

            migrationBuilder.DropColumn(
                name: "customer_signed_by_ip",
                table: "Contracts");

            migrationBuilder.DropColumn(
                name: "owner_signed_by_ip",
                table: "Contracts");
        }
    }
}
