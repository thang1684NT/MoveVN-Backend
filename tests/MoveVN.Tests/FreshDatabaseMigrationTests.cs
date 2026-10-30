using FluentAssertions;
using Microsoft.EntityFrameworkCore;
using MoveVN.Infrastructure.Persistence;
using Npgsql;

namespace MoveVN.Tests;

/// <summary>
/// Regression: a brand-new deployment runs EF migrations before DbInitializer seeds
/// the admin account. The 20260714131429 reconciliation migration used to raise
/// "Cannot reconcile platform fees because no admin account exists", which aborted
/// the whole startup on an empty database. This test replays every migration into a
/// throwaway database (no users/roles/admin rows) and expects the full chain to apply.
///
/// A dedicated database is required: EF's history-table existence probe matches
/// "__EFMigrationsHistory" by name across the whole database, so a throwaway *schema*
/// inside an already-migrated database makes EF skip migrations or fail to read history.
/// </summary>
public class FreshDatabaseMigrationTests
{
    private const string LatestMigration = "20261029010000_AddBookingSecurityDepositAmount";

    [MoneyPostgresFact]
    public async Task All_migrations_apply_on_an_empty_database_without_a_seeded_admin()
    {
        var source = Environment.GetEnvironmentVariable("MONEY_TEST_POSTGRES")
            ?? throw new InvalidOperationException("MONEY_TEST_POSTGRES is not configured.");

        var sourceBuilder = new NpgsqlConnectionStringBuilder(source);
        if (!string.Equals(sourceBuilder.Host, "127.0.0.1", StringComparison.Ordinal))
        {
            throw new InvalidOperationException("Fresh migration tests require an isolated 127.0.0.1 PostgreSQL.");
        }

        var database = "movevn_fresh_" + Guid.NewGuid().ToString("N");
        var quotedDatabase = "\"" + database + "\"";

        var maintenance = new NpgsqlConnectionStringBuilder(source)
        {
            Database = "postgres",
            Pooling = false
        }.ConnectionString;

        var target = new NpgsqlConnectionStringBuilder(source)
        {
            Database = database,
            Pooling = false,
            SearchPath = null
        }.ConnectionString;

        await using (var admin = new NpgsqlConnection(maintenance))
        {
            await admin.OpenAsync();
            await using var create = new NpgsqlCommand($"CREATE DATABASE {quotedDatabase} TEMPLATE template0", admin);
            await create.ExecuteNonQueryAsync();
        }

        try
        {
            await using (var bootstrap = new NpgsqlConnection(target))
            {
                await bootstrap.OpenAsync();
                await using var extension = new NpgsqlCommand("CREATE EXTENSION IF NOT EXISTS vector", bootstrap);
                await extension.ExecuteNonQueryAsync();
            }

            var options = new DbContextOptionsBuilder<AppDbContext>()
                .UseNpgsql(target)
                .Options;
            await using (var db = new AppDbContext(options))
            {
                await db.Database.MigrateAsync();

                var applied = await db.Database.GetAppliedMigrationsAsync();
                applied.Should().Contain(LatestMigration);
                (await db.Database.GetPendingMigrationsAsync()).Should().BeEmpty();

                // The EF model maps this column but no earlier migration created it, which made
                // contract lifecycle fail at runtime on migration-only databases.
                var hasColumn = await db.Database
                    .SqlQueryRaw<int>(
                        "SELECT 1 AS \"Value\" FROM information_schema.columns " +
                        "WHERE table_schema = 'public' AND table_name = 'Bookings' " +
                        "AND column_name = 'security_deposit_amount'")
                    .ToListAsync();
                hasColumn.Should().ContainSingle();
            }
        }
        finally
        {
            NpgsqlConnection.ClearAllPools();
            await using var admin = new NpgsqlConnection(maintenance);
            await admin.OpenAsync();
            await using var drop = new NpgsqlCommand($"DROP DATABASE IF EXISTS {quotedDatabase} WITH (FORCE)", admin);
            await drop.ExecuteNonQueryAsync();
        }
    }
}
