using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace MoveVN.Infrastructure.Persistence.Migrations
{
    /// <inheritdoc />
    public partial class HardenMoneyFlowConcurrency : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.AddColumn<string>(
                name: "contract_version",
                table: "Payments",
                type: "text",
                nullable: true);

            migrationBuilder.AddColumn<int>(
                name: "revision",
                table: "Payments",
                type: "integer",
                nullable: false,
                defaultValue: 0);

            migrationBuilder.AddColumn<int>(
                name: "revision",
                table: "Contracts",
                type: "integer",
                nullable: false,
                defaultValue: 0);

            migrationBuilder.AddColumn<int>(
                name: "revision",
                table: "Bookings",
                type: "integer",
                nullable: false,
                defaultValue: 0);

            // Recover only explicit version references. Ambiguous legacy payments remain
            // unassigned and require reconciliation before any extension refund.
            migrationBuilder.Sql("""
                UPDATE "Payments" p
                SET contract_version = c.version
                FROM "Contracts" c
                WHERE p.booking_id = c.booking_id
                  AND p.type = 'BookingDepositTopUp'
                  AND p.contract_version IS NULL
                  AND (p.idempotency_key = 'ext_topup_wallet_' || p.booking_id::text || '_' || c.version
                       OR p.note LIKE '%(v' || c.version || ')%');
                """);
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropColumn(
                name: "contract_version",
                table: "Payments");

            migrationBuilder.DropColumn(
                name: "revision",
                table: "Payments");

            migrationBuilder.DropColumn(
                name: "revision",
                table: "Contracts");

            migrationBuilder.DropColumn(
                name: "revision",
                table: "Bookings");
        }
    }
}
