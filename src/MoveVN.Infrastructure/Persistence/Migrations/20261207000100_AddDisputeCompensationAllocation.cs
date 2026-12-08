using Microsoft.EntityFrameworkCore.Infrastructure;
using Microsoft.EntityFrameworkCore.Migrations;

namespace MoveVN.Infrastructure.Persistence.Migrations;

[DbContext(typeof(AppDbContext))]
[Migration("20261207000100_AddDisputeCompensationAllocation")]
public sealed class AddDisputeCompensationAllocation : Migration
{
    protected override void Up(MigrationBuilder migrationBuilder)
    {
        migrationBuilder.AddColumn<decimal>(name: "compensation_total_amount", table: "Disputes", type: "numeric(18,0)", precision: 18, scale: 0, nullable: true);
        migrationBuilder.AddColumn<decimal>(name: "customer_responsibility_percent", table: "Disputes", type: "numeric(5,2)", precision: 5, scale: 2, nullable: true);
        migrationBuilder.AddColumn<decimal>(name: "owner_responsibility_percent", table: "Disputes", type: "numeric(5,2)", precision: 5, scale: 2, nullable: true);
    }

    protected override void Down(MigrationBuilder migrationBuilder)
    {
        migrationBuilder.DropColumn(name: "compensation_total_amount", table: "Disputes");
        migrationBuilder.DropColumn(name: "customer_responsibility_percent", table: "Disputes");
        migrationBuilder.DropColumn(name: "owner_responsibility_percent", table: "Disputes");
    }
}
