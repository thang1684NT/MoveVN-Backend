using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Infrastructure;
using Microsoft.EntityFrameworkCore.Storage;
using MoveVN.Domain.Entities;
using MoveVN.Infrastructure.Persistence;
using Npgsql;

namespace MoveVN.Tests;

// PostgreSQL-gated verification for sponsor_obligations.
// Skips without MONEY_TEST_POSTGRES; never touches production/shared data:
// each run creates an isolated schema and drops it afterwards.
// NOTE (per task constraints): a passing Sqlite unique test does NOT prove
// PostgreSQL behavior — THESE tests are the PostgreSQL proof, when run.
public class SponsorObligationPostgresTests
{
    private sealed class SponsorPgContext(DbContextOptions<AppDbContext> options) : AppDbContext(options)
    {
        protected override void OnModelCreating(ModelBuilder builder)
        {
            base.OnModelCreating(builder);
            foreach (var type in builder.Model.GetEntityTypes().Select(x => x.ClrType).ToArray())
                if (type != typeof(SponsorObligation))
                    builder.Ignore(type);
        }
    }

    private sealed class Fixture : IAsyncDisposable
    {
        private readonly string _connection;
        public SponsorPgContext Db { get; }

        private Fixture(string connection)
        {
            _connection = connection;
            Db = new SponsorPgContext(new DbContextOptionsBuilder<AppDbContext>().UseNpgsql(connection).Options);
        }

        public SponsorPgContext NewDb()
            => new(new DbContextOptionsBuilder<AppDbContext>().UseNpgsql(_connection).Options);

        private string SchemaName() => new NpgsqlConnectionStringBuilder(_connection).SearchPath!;

        public static async Task<Fixture> CreateAsync()
        {
            var source = MoneyPostgresFixture.TestConnection
                ?? throw new InvalidOperationException("MONEY_TEST_POSTGRES is not configured.");
            var fx = new Fixture(new NpgsqlConnectionStringBuilder(source)
            {
                SearchPath = "sponsor_test_" + Guid.NewGuid().ToString("N"),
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
    public async Task UniqueIdempotencyKey_Enforced_OnPostgres()
    {
        await using var fx = await Fixture.CreateAsync();
        await fx.Db.Set<SponsorObligation>().AddAsync(new SponsorObligation
        {
            BookingId = 1,
            PromotionId = 7,
            SponsorType = "System",
            DiscountAmount = 200_000m,
            OwnerShare = 0m,
            ObligatedAmount = 200_000m,
            Status = "Pending",
            IdempotencyKey = "pg_dup_key",
        });
        await fx.Db.SaveChangesAsync();

        await using var db2 = fx.NewDb();
        await db2.Set<SponsorObligation>().AddAsync(new SponsorObligation
        {
            BookingId = 2,
            PromotionId = 7,
            SponsorType = "System",
            DiscountAmount = 100_000m,
            OwnerShare = 0m,
            ObligatedAmount = 100_000m,
            Status = "Pending",
            IdempotencyKey = "pg_dup_key",
        });

        await Assert.ThrowsAsync<DbUpdateException>(() => db2.SaveChangesAsync());
    }

    [MoneyPostgresFact]
    public async Task MoneyColumns_RoundTrip_AsWholeVnd_OnPostgres()
    {
        await using var fx = await Fixture.CreateAsync();
        await fx.Db.Set<SponsorObligation>().AddAsync(new SponsorObligation
        {
            BookingId = 3,
            PromotionId = 8,
            SponsorType = "Shared",
            DiscountAmount = 200_000m,
            OwnerShare = 100_000m,
            ObligatedAmount = 100_000m,
            EligibleAmount = 60_000m,
            Status = "Eligible",
            IdempotencyKey = "pg_money_key",
        });
        await fx.Db.SaveChangesAsync();

        await using var db2 = fx.NewDb();
        var stored = await db2.Set<SponsorObligation>().SingleAsync(o => o.IdempotencyKey == "pg_money_key");
        Assert.Equal(100_000m, stored.ObligatedAmount);
        Assert.Equal(60_000m, stored.EligibleAmount);
    }
}
