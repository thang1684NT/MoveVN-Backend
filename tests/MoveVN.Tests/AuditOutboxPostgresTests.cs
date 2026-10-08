using FluentAssertions;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Diagnostics;
using MoveVN.Domain.Entities;
using MoveVN.Infrastructure.Persistence;

namespace MoveVN.Tests;

public class AuditOutboxPostgresTests
{
    private sealed class RejectAudit : SaveChangesInterceptor
    {
        public override ValueTask<InterceptionResult<int>> SavingChangesAsync(DbContextEventData data, InterceptionResult<int> result, CancellationToken ct = default)
        {
            if (data.Context!.ChangeTracker.Entries<AuditOutboxEvent>().Any(e => e.State == EntityState.Added)) throw new InvalidOperationException("Simulated outbox write failure");
            return ValueTask.FromResult(result);
        }
    }

    [MoneyPostgresFact]
    public async Task OutboxInsertFailure_RollsBackBalanceAndLedgerTogether()
    {
        await using var f = await MoneyPostgresFixture.CreateAsync();
        f.Db.Users.Add(new User { Id = 8, Email = "audit-owner@test.invalid", FullName = "Chủ xe" });
        f.Db.Wallets.Add(new Wallet { Id = 8, UserId = 8, Balance = 500_000 }); await f.Db.SaveChangesAsync();
        await using var db = new MoneyPostgresContext(new DbContextOptionsBuilder<AppDbContext>().UseNpgsql(f.Db.Database.GetConnectionString()).AddInterceptors(new RejectAudit()).Options, AuditDurabilityTests.Context());
        var wallet = await db.Wallets.SingleAsync(); wallet.Balance -= 100_000;
        db.WalletTransactions.Add(new WalletTransaction { WalletId = 8, Type = "BookingPayment", Amount = -100_000, BalanceAfter = 400_000, IdempotencyKey = "audit-rollback" });
        await db.Invoking(d => d.SaveChangesAsync()).Should().ThrowAsync<InvalidOperationException>();
        await using var check = f.NewDb(); (await check.Wallets.SingleAsync()).Balance.Should().Be(500_000);
        (await check.WalletTransactions.CountAsync()).Should().Be(0); (await check.AuditOutboxEvents.CountAsync()).Should().Be(0);
    }

    [MoneyPostgresFact]
    public async Task CommitStoresBalanceLedgerAndMongoDeliveryEventsInOneTransaction()
    {
        await using var f = await MoneyPostgresFixture.CreateAsync();
        f.Db.Users.Add(new User { Id = 8, Email = "audit-owner@test.invalid", FullName = "Chủ xe" });
        f.Db.Wallets.Add(new Wallet { Id = 8, UserId = 8, Balance = 500_000 }); await f.Db.SaveChangesAsync();
        await using var db = new MoneyPostgresContext(new DbContextOptionsBuilder<AppDbContext>().UseNpgsql(f.Db.Database.GetConnectionString()).Options, AuditDurabilityTests.Context());
        var wallet = await db.Wallets.SingleAsync(); wallet.Balance -= 100_000;
        db.WalletTransactions.Add(new WalletTransaction { WalletId = 8, Type = "BookingPayment", Amount = -100_000, BalanceAfter = 400_000, IdempotencyKey = "audit-commit" });
        await db.SaveChangesAsync();
        await using var check = f.NewDb(); (await check.Wallets.SingleAsync()).Balance.Should().Be(400_000);
        (await check.WalletTransactions.CountAsync()).Should().Be(1); (await check.AuditOutboxEvents.CountAsync()).Should().Be(2);
    }
}
