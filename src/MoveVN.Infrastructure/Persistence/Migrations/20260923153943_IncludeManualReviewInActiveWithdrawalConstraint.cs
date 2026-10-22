using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace MoveVN.Infrastructure.Persistence.Migrations
{
    /// <inheritdoc />
    public partial class IncludeManualReviewInActiveWithdrawalConstraint : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropIndex(
                name: "IX_WithdrawalRequests_user_id",
                table: "WithdrawalRequests");

            migrationBuilder.CreateIndex(
                name: "IX_WithdrawalRequests_user_id",
                table: "WithdrawalRequests",
                column: "user_id",
                unique: true,
                filter: "status IN ('Pending','Approved','NeedsManualReview')");
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropIndex(
                name: "IX_WithdrawalRequests_user_id",
                table: "WithdrawalRequests");

            migrationBuilder.CreateIndex(
                name: "IX_WithdrawalRequests_user_id",
                table: "WithdrawalRequests",
                column: "user_id",
                unique: true,
                filter: "status IN ('Pending','Approved')");
        }
    }
}
