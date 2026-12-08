using FluentAssertions;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Infrastructure;
using Microsoft.EntityFrameworkCore.Migrations;
using MoveVN.Domain.Entities;
using MoveVN.Infrastructure.Persistence;

namespace MoveVN.Tests;

public class DisputeCompensationSchemaTests
{
    [Fact]
    public void AllocationMigration_GeneratesAdditivePostgresSql_WithoutConnectingToDatabase()
    {
        using var db = new AppDbContext(new DbContextOptionsBuilder<AppDbContext>()
            .UseNpgsql("Host=127.0.0.1;Database=dispute_schema_test;Username=test").Options);
        var snapshot = new MoveVN.Infrastructure.Persistence.Migrations.AppDbContextModelSnapshot().Model.FindEntityType(typeof(Dispute).FullName!)!;
        foreach (var name in new[] { nameof(Dispute.CompensationTotalAmount), nameof(Dispute.CustomerResponsibilityPercent), nameof(Dispute.OwnerResponsibilityPercent) })
        {
            var stored = snapshot.FindProperty(name)!;
            var current = db.Model.FindEntityType(typeof(Dispute))!.FindProperty(name)!;
            stored.Should().NotBeNull($"the snapshot must include {name}; available: {string.Join(", ", snapshot.GetProperties().Select(property => property.Name))}");
            stored.IsNullable.Should().BeTrue();
            stored.GetColumnType().Should().Be(current.GetColumnType());
            stored.GetPrecision().Should().Be(current.GetPrecision());
            stored.GetScale().Should().Be(current.GetScale());
        }
        var sql = db.GetService<IMigrator>().GenerateScript("20261204000100_AddProtectedDocumentStorage", "20261207000100_AddDisputeCompensationAllocation");
        sql.Should().Contain("ALTER TABLE \"Disputes\" ADD compensation_total_amount numeric(18,0)");
        sql.Should().Contain("ALTER TABLE \"Disputes\" ADD customer_responsibility_percent numeric(5,2)");
        sql.Should().Contain("ALTER TABLE \"Disputes\" ADD owner_responsibility_percent numeric(5,2)");
        sql.Should().NotContain("DROP ");
    }
}
