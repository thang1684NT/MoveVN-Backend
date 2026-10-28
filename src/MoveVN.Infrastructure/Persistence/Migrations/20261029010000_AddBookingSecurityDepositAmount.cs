using Microsoft.EntityFrameworkCore.Infrastructure;
using Microsoft.EntityFrameworkCore.Migrations;
using MoveVN.Infrastructure.Persistence;

#nullable disable

namespace MoveVN.Infrastructure.Persistence.Migrations
{
    /// <summary>
    /// Booking.SecurityDepositAmount has been part of the EF model (and the model snapshot) for
    /// a long time, but no EF migration ever added the column to "Bookings". Databases that were
    /// built from migrations alone therefore failed at runtime with
    /// "column b.security_deposit_amount does not exist" (contract lifecycle, booking inserts).
    ///
    /// The column is added idempotently so databases that already got it from a manual SQL fix
    /// are unaffected.
    /// </summary>
    [DbContext(typeof(AppDbContext))]
    [Migration("20261029010000_AddBookingSecurityDepositAmount")]
    public partial class AddBookingSecurityDepositAmount : Migration
    {
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.Sql(
                """
                ALTER TABLE "Bookings"
                    ADD COLUMN IF NOT EXISTS security_deposit_amount numeric(15,2) NOT NULL DEFAULT 0;
                """);
        }

        protected override void Down(MigrationBuilder migrationBuilder)
        {
            // Historical financial snapshot; dropping it would lose data, so rollback is a no-op.
        }
    }
}
