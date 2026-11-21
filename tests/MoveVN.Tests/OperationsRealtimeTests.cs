using Microsoft.Data.Sqlite;
using Microsoft.EntityFrameworkCore;
using MoveVN.Domain.Entities;
using MoveVN.Infrastructure.Persistence;

namespace MoveVN.Tests;

public sealed class OperationsRealtimeTests
{
    private sealed class TicketContext(DbContextOptions<AppDbContext> options, OperationsChanges changes) : AppDbContext(options, operationsChanges: changes)
    {
        protected override void OnModelCreating(ModelBuilder builder)
        {
            foreach (var entity in builder.Model.GetEntityTypes().ToArray())
                if (entity.ClrType != typeof(SupportTicket)) builder.Ignore(entity.ClrType);
            builder.Entity<SupportTicket>().ToTable("SupportTickets");
        }
    }

    [Fact]
    public async Task RolledBackWritesDoNotNotifyAndCommittedBatchNotifiesAfterCommit()
    {
        await using var connection = new SqliteConnection("Data Source=:memory:");
        await connection.OpenAsync();
        var changes = new OperationsChanges();
        await using var db = new TicketContext(new DbContextOptionsBuilder<AppDbContext>().UseSqlite(connection)
            .AddInterceptors(changes).Options, changes);
        await db.Database.EnsureCreatedAsync();

        await using (var transaction = await db.Database.BeginTransactionAsync())
        {
            db.SupportTickets.Add(new SupportTicket { Subject = "Rolled back" });
            await db.SaveChangesAsync();
            Assert.Equal(OperationsArea.None, changes.Take());
            await transaction.RollbackAsync();
            Assert.Equal(OperationsArea.None, changes.Take());
        }
        db.ChangeTracker.Clear();

        await using (var transaction = await db.Database.BeginTransactionAsync())
        {
            db.SupportTickets.Add(new SupportTicket { Subject = "Committed" });
            await db.SaveChangesAsync();
            Assert.Equal(OperationsArea.None, changes.Take());
            await transaction.CommitAsync();
        }
        Assert.Equal(OperationsArea.Workspace, changes.Take());
        Assert.Equal(OperationsArea.None, changes.Take());
        Assert.Equal(1, await db.SupportTickets.CountAsync());
    }
}
