using System;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace MoveVN.Infrastructure.Persistence.Migrations
{
    /// <inheritdoc />
    public partial class AddContractFeature : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropColumn(
                name: "customer_signature_data",
                table: "Contracts");

            migrationBuilder.DropColumn(
                name: "pdf_url",
                table: "Contracts");

            migrationBuilder.AddColumn<long>(
                name: "created_by",
                table: "Contracts",
                type: "bigint",
                nullable: true);

            migrationBuilder.AddColumn<long>(
                name: "customer_id",
                table: "Contracts",
                type: "bigint",
                nullable: false,
                defaultValue: 0L);

            migrationBuilder.AddColumn<string>(
                name: "customer_sign_status",
                table: "Contracts",
                type: "text",
                nullable: false,
                defaultValue: "");

            migrationBuilder.AddColumn<string>(
                name: "data_snapshot_json",
                table: "Contracts",
                type: "text",
                nullable: false,
                defaultValue: "");

            migrationBuilder.AddColumn<long>(
                name: "owner_id",
                table: "Contracts",
                type: "bigint",
                nullable: false,
                defaultValue: 0L);

            migrationBuilder.AddColumn<string>(
                name: "owner_sign_status",
                table: "Contracts",
                type: "text",
                nullable: false,
                defaultValue: "");

            migrationBuilder.AddColumn<DateTime>(
                name: "sent_at",
                table: "Contracts",
                type: "timestamp with time zone",
                nullable: true);

            migrationBuilder.AddColumn<string>(
                name: "sign_method",
                table: "Contracts",
                type: "text",
                nullable: false,
                defaultValue: "");

            migrationBuilder.AddColumn<string>(
                name: "status",
                table: "Contracts",
                type: "text",
                nullable: false,
                defaultValue: "");

            migrationBuilder.AddColumn<DateTime>(
                name: "updated_at",
                table: "Contracts",
                type: "timestamp with time zone",
                nullable: false,
                defaultValue: new DateTime(1, 1, 1, 0, 0, 0, 0, DateTimeKind.Unspecified));

            migrationBuilder.AddColumn<string>(
                name: "verification_code",
                table: "Contracts",
                type: "text",
                nullable: false,
                defaultValue: "");

            migrationBuilder.AddColumn<string>(
                name: "version",
                table: "Contracts",
                type: "text",
                nullable: false,
                defaultValue: "");

            migrationBuilder.CreateIndex(
                name: "IX_Contracts_booking_id_id",
                table: "Contracts",
                columns: new[] { "booking_id", "id" });

            migrationBuilder.CreateIndex(
                name: "IX_Contracts_booking_id_status",
                table: "Contracts",
                columns: new[] { "booking_id", "status" });

            migrationBuilder.CreateIndex(
                name: "IX_Contracts_contract_number",
                table: "Contracts",
                column: "contract_number",
                unique: true);

            migrationBuilder.CreateIndex(
                name: "IX_Contracts_customer_id",
                table: "Contracts",
                column: "customer_id");

            migrationBuilder.CreateIndex(
                name: "IX_Contracts_owner_id",
                table: "Contracts",
                column: "owner_id");

            migrationBuilder.AddForeignKey(
                name: "FK_Contracts_Bookings_booking_id",
                table: "Contracts",
                column: "booking_id",
                principalTable: "Bookings",
                principalColumn: "id",
                onDelete: ReferentialAction.Cascade);

            migrationBuilder.AddForeignKey(
                name: "FK_Contracts_Users_customer_id",
                table: "Contracts",
                column: "customer_id",
                principalTable: "Users",
                principalColumn: "id",
                onDelete: ReferentialAction.Restrict);

            migrationBuilder.AddForeignKey(
                name: "FK_Contracts_Users_owner_id",
                table: "Contracts",
                column: "owner_id",
                principalTable: "Users",
                principalColumn: "id",
                onDelete: ReferentialAction.Restrict);
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropForeignKey(
                name: "FK_Contracts_Bookings_booking_id",
                table: "Contracts");

            migrationBuilder.DropForeignKey(
                name: "FK_Contracts_Users_customer_id",
                table: "Contracts");

            migrationBuilder.DropForeignKey(
                name: "FK_Contracts_Users_owner_id",
                table: "Contracts");

            migrationBuilder.DropIndex(
                name: "IX_Contracts_booking_id_id",
                table: "Contracts");

            migrationBuilder.DropIndex(
                name: "IX_Contracts_booking_id_status",
                table: "Contracts");

            migrationBuilder.DropIndex(
                name: "IX_Contracts_contract_number",
                table: "Contracts");

            migrationBuilder.DropIndex(
                name: "IX_Contracts_customer_id",
                table: "Contracts");

            migrationBuilder.DropIndex(
                name: "IX_Contracts_owner_id",
                table: "Contracts");

            migrationBuilder.DropColumn(
                name: "created_by",
                table: "Contracts");

            migrationBuilder.DropColumn(
                name: "customer_id",
                table: "Contracts");

            migrationBuilder.DropColumn(
                name: "customer_sign_status",
                table: "Contracts");

            migrationBuilder.DropColumn(
                name: "data_snapshot_json",
                table: "Contracts");

            migrationBuilder.DropColumn(
                name: "owner_id",
                table: "Contracts");

            migrationBuilder.DropColumn(
                name: "owner_sign_status",
                table: "Contracts");

            migrationBuilder.DropColumn(
                name: "sent_at",
                table: "Contracts");

            migrationBuilder.DropColumn(
                name: "sign_method",
                table: "Contracts");

            migrationBuilder.DropColumn(
                name: "status",
                table: "Contracts");

            migrationBuilder.DropColumn(
                name: "updated_at",
                table: "Contracts");

            migrationBuilder.DropColumn(
                name: "verification_code",
                table: "Contracts");

            migrationBuilder.DropColumn(
                name: "version",
                table: "Contracts");

            migrationBuilder.AddColumn<string>(
                name: "customer_signature_data",
                table: "Contracts",
                type: "text",
                nullable: true);

            migrationBuilder.AddColumn<string>(
                name: "pdf_url",
                table: "Contracts",
                type: "text",
                nullable: true);
        }
    }
}