using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace MoveVN.Infrastructure.Persistence.Migrations
{
    /// <inheritdoc />
    public partial class UpdateContractNumberVersionUnique : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropIndex(
                name: "IX_Contracts_contract_number",
                table: "Contracts");

            migrationBuilder.CreateIndex(
                name: "IX_Contracts_contract_number_version",
                table: "Contracts",
                columns: new[] { "contract_number", "version" },
                unique: true);
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropIndex(
                name: "IX_Contracts_contract_number_version",
                table: "Contracts");

            migrationBuilder.CreateIndex(
                name: "IX_Contracts_contract_number",
                table: "Contracts",
                column: "contract_number",
                unique: true);
        }
    }
}
