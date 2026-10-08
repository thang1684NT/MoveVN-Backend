using FluentAssertions;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Infrastructure;
using Microsoft.EntityFrameworkCore.Storage;
using MoveVN.Domain.Entities;
using MoveVN.Domain.Enums;
using MoveVN.Infrastructure.Persistence;
using Npgsql;

namespace MoveVN.Tests;

public sealed class MoneyPostgresFactAttribute : FactAttribute
{
    public MoneyPostgresFactAttribute()
    {
        if (string.IsNullOrWhiteSpace(MoneyPostgresFixture.TestConnection))
            Skip = "Set MONEY_TEST_POSTGRES to an isolated PostgreSQL test database.";
    }
}

internal sealed class MoneyPostgresFixture : IAsyncDisposable
{
    public static string? TestConnection => Environment.GetEnvironmentVariable("MONEY_TEST_POSTGRES");
    private readonly string _schema = "money_test_" + Guid.NewGuid().ToString("N");
    private readonly string _connection;
    public MoneyPostgresContext Db { get; }

    private MoneyPostgresFixture()
    {
        var source = TestConnection
            ?? throw new InvalidOperationException("MONEY_TEST_POSTGRES is not configured.");
        var builder = new NpgsqlConnectionStringBuilder(source)
        {
            SearchPath = _schema,
            Pooling = false
        };
        _connection = builder.ConnectionString;
        Db = NewDb();
    }

    public MoneyPostgresContext NewDb() => new(new DbContextOptionsBuilder<AppDbContext>()
        .UseNpgsql(_connection).Options);

    public static async Task<MoneyPostgresFixture> CreateAsync()
    {
        var fixture = new MoneyPostgresFixture();
        // The generated schema name is restricted to a fixed prefix and hex UUID.
        await fixture.Db.Database.ExecuteSqlRawAsync("CREATE SCHEMA " + fixture._schema);
        await fixture.Db.GetService<IRelationalDatabaseCreator>().CreateTablesAsync();
        return fixture;
    }

    public async ValueTask DisposeAsync()
    {
        await Db.Database.ExecuteSqlRawAsync("DROP SCHEMA " + _schema + " CASCADE");
        await Db.DisposeAsync();
    }
}

internal sealed class MoneyPostgresContext(DbContextOptions<AppDbContext> options, MoveVN.Infrastructure.Services.AuditExecutionContext? audit = null) : AppDbContext(options, audit)
{
    protected override void OnModelCreating(ModelBuilder builder)
    {
        base.OnModelCreating(builder);
        var keep = new[] { typeof(User), typeof(Wallet), typeof(WalletTransaction), typeof(WithdrawalRequest), typeof(AuditOutboxEvent), typeof(AuditLog) };
        foreach (var type in builder.Model.GetEntityTypes().Select(x => x.ClrType).ToArray())
            if (!keep.Contains(type)) builder.Ignore(type);
    }
}

public class MoneyPostgresTests
{
    [MoneyPostgresFact]
    public async Task ConcurrentWalletUpdates_RejectStaleDebit_OnPostgres()
    {
        await using var fixture = await MoneyPostgresFixture.CreateAsync();
        fixture.Db.Users.Add(new User { Id = 90001, Email = "money-owner@test.invalid", FullName = "Money Owner" });
        fixture.Db.Wallets.Add(new Wallet { Id = 90001, UserId = 90001, Balance = 500_000m });
        await fixture.Db.SaveChangesAsync();

        await using var first = fixture.NewDb();
        await using var second = fixture.NewDb();
        var wallet1 = await first.Wallets.SingleAsync(x => x.Id == 90001);
        var wallet2 = await second.Wallets.SingleAsync(x => x.Id == 90001);
        wallet1.Balance -= 300_000m;
        wallet2.Balance -= 300_000m;
        await first.SaveChangesAsync();

        await second.Invoking(x => x.SaveChangesAsync()).Should().ThrowAsync<DbUpdateConcurrencyException>();
        await using var verify = fixture.NewDb();
        (await verify.Wallets.SingleAsync(x => x.Id == 90001)).Balance.Should().Be(200_000m);
    }

    [MoneyPostgresFact]
    public async Task MoneyTransaction_RollsBackLedgerAndBalanceTogether_OnPostgres()
    {
        await using var fixture = await MoneyPostgresFixture.CreateAsync();
        fixture.Db.Users.Add(new User { Id = 90002, Email = "rollback-owner@test.invalid", FullName = "Rollback Owner" });
        fixture.Db.Wallets.Add(new Wallet { Id = 90002, UserId = 90002, Balance = 500_000m });
        await fixture.Db.SaveChangesAsync();
        var unit = new UnitOfWork(fixture.Db);

        await unit.Invoking(x => x.ExecuteInTransactionAsync(async ct =>
        {
            var wallet = await fixture.Db.Wallets.SingleAsync(w => w.Id == 90002, ct);
            wallet.Balance -= 100_000m;
            fixture.Db.WalletTransactions.Add(new WalletTransaction
            {
                WalletId = wallet.Id,
                Type = WalletTransactionType.Withdrawal,
                Amount = -100_000m,
                BalanceAfter = wallet.Balance,
                IdempotencyKey = "postgres_rollback_test",
                Status = "Pending"
            });
            await fixture.Db.SaveChangesAsync(ct);
            throw new InvalidOperationException("simulate failure before commit");
        })).Should().ThrowAsync<InvalidOperationException>();

        await using var verify = fixture.NewDb();
        (await verify.Wallets.SingleAsync(x => x.Id == 90002)).Balance.Should().Be(500_000m);
        (await verify.WalletTransactions.CountAsync()).Should().Be(0);
    }

    [MoneyPostgresFact]
    public async Task DatabaseUniqueIndex_AllowsOnlyOneActiveWithdrawalPerUser_OnPostgres()
    {
        await using var fixture = await MoneyPostgresFixture.CreateAsync();
        fixture.Db.Users.Add(new User { Id = 90003, Email = "unique-owner@test.invalid", FullName = "Unique Owner" });
        fixture.Db.Wallets.Add(new Wallet { Id = 90003, UserId = 90003, Balance = 500_000m });
        fixture.Db.WalletTransactions.AddRange(
            new WalletTransaction { Id = 900031, WalletId = 90003, Type = WalletTransactionType.Withdrawal, Amount = -10_000m, BalanceAfter = 490_000m, IdempotencyKey = "active_wd_1", Status = "Pending" },
            new WalletTransaction { Id = 900032, WalletId = 90003, Type = WalletTransactionType.Withdrawal, Amount = -10_000m, BalanceAfter = 480_000m, IdempotencyKey = "active_wd_2", Status = "Pending" });
        await fixture.Db.SaveChangesAsync();

        await using var first = fixture.NewDb();
        await using var second = fixture.NewDb();
        first.WithdrawalRequests.Add(Request(900031));
        second.WithdrawalRequests.Add(Request(900032));
        await first.SaveChangesAsync();
        await second.Invoking(x => x.SaveChangesAsync()).Should().ThrowAsync<DbUpdateException>();
        await using var verify = fixture.NewDb();
        (await verify.WithdrawalRequests.CountAsync()).Should().Be(1);

        static WithdrawalRequest Request(long transactionId) => new()
        {
            UserId = 90003,
            WalletTransactionId = transactionId,
            Amount = 10_000m,
            BankAccountNumber = "123456789",
            BankName = "VIETCOMBANK",
            BankAccountHolderName = "UNIQUE OWNER",
            Status = "Pending"
        };
    }
}
