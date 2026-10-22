using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Infrastructure;
using Microsoft.EntityFrameworkCore.Storage;
using MoveVN.Infrastructure.Persistence;
using MoveVN.Infrastructure.Persistence.Repositories;
using Npgsql;

namespace MoveVN.Tests;

// P1: PostgreSQL concurrency proof. Skips without MONEY_TEST_POSTGRES; each run
// uses an isolated schema and drops it afterwards (never prod/shared data).
public class SponsorBudgetPostgresTests
{
    private sealed class BudgetPgContext(DbContextOptions<AppDbContext> options) : AppDbContext(options)
    {
        protected override void OnModelCreating(ModelBuilder builder)
        {
            base.OnModelCreating(builder);
            foreach (var type in builder.Model.GetEntityTypes().Select(x => x.ClrType).ToArray())
                if (type != typeof(MoveVN.Domain.Entities.SponsorBudgetCounter)
                    && type != typeof(MoveVN.Domain.Entities.SponsorBudgetReservation))
                    builder.Ignore(type);
        }
    }

    private sealed class Fixture : IAsyncDisposable
    {
        private readonly string _connection;
        public BudgetPgContext Db { get; }

        private Fixture(string connection)
        {
            _connection = connection;
            Db = NewDb();
        }

        public BudgetPgContext NewDb()
            => new(new DbContextOptionsBuilder<AppDbContext>().UseNpgsql(_connection).Options);

        private string SchemaName() => new NpgsqlConnectionStringBuilder(_connection).SearchPath!;

        public static async Task<Fixture> CreateAsync()
        {
            var source = MoneyPostgresFixture.TestConnection
                ?? throw new InvalidOperationException("MONEY_TEST_POSTGRES is not configured.");
            var fx = new Fixture(new NpgsqlConnectionStringBuilder(source)
            {
                SearchPath = "sponsor_budget_test_" + Guid.NewGuid().ToString("N"),
                Pooling = false,
            }.ConnectionString);
            await fx.Db.Database.ExecuteSqlRawAsync("CREATE SCHEMA " + fx.SchemaName());
            await fx.Db.GetService<IRelationalDatabaseCreator>().CreateTablesAsync();
            return fx;
        }

        public async ValueTask DisposeAsync()
        {
            await Db.Database.ExecuteSqlRawAsync("DROP SCHEMA " + SchemaName() + " CASCADE");
            await Db.DisposeAsync();
        }
    }

    [MoneyPostgresFact]
    public async Task Concurrent_reservations_never_overshoot_budget_on_postgres()
    {
        await using var fx = await Fixture.CreateAsync();
        const decimal budget = 1_000m;
        const decimal amount = 100m;
        const int attempts = 30; // 30 x 100 = 3000 >> budget; at most 10 may succeed.

        using var gate = new ManualResetEventSlim(false);
        var tasks = Enumerable.Range(0, attempts).Select(i => Task.Run(async () =>
        {
            await using var db = fx.NewDb();
            var repo = new SponsorBudgetRepository(db);
            gate.Wait();
            try
            {
                return await repo.TryReserveAsync("2026-10-01", budget, amount, promotionId: 7, bookingId: 1000 + i, idempotencyKey: $"pg_k_{i}");
            }
            catch
            {
                return false;
            }
        })).ToArray();

        gate.Set();
        var results = await Task.WhenAll(tasks);

        var successes = results.Count(r => r);
        Assert.True(successes <= (int)(budget / amount), $"reserved {successes * amount} over budget {budget}");

        await using var check = fx.NewDb();
        var committed = await new SponsorBudgetRepository(check).GetCommittedAsync("2026-10-01");
        Assert.Equal(successes * amount, committed);
        Assert.True(committed <= budget);
    }
}
