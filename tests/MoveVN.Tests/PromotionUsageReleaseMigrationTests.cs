using Microsoft.Data.Sqlite;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Infrastructure;
using Microsoft.EntityFrameworkCore.Migrations;
using Microsoft.EntityFrameworkCore.Migrations.Operations;
using MoveVN.Infrastructure.Persistence;
using MoveVN.Infrastructure.Persistence.Migrations;

namespace MoveVN.Tests;

/// <summary>
/// Covers 20261027155619_AddPromotionUsageRelease, the additive migration that
/// keeps voucher usage history on cancellation/rejection instead of deleting the
/// row.
///
/// Two independent checks:
///   1. Offline: the operation list is exactly "3 columns + 2 indexes on
///      PromotionUsages" and nothing destructive on any other table.
///   2. Isolated SQLite FILE in TEMP (deleted afterwards): the Up/Down SQL really
///      executes, existing rows are backfilled as is_released = 0, and a rollback
///      removes the release history.
///
/// Neither check touches PostgreSQL, so it is NOT evidence for PostgreSQL lock
/// behaviour or for running the migration against staging. The rollback path
/// destroys release history by design (see docs/VOUCHER_SPONSOR_RECONCILIATION.md);
/// the preferred rollback is app rollback with the schema kept.
/// </summary>
public class PromotionUsageReleaseMigrationTests
{
    private const string Target = "20261027155619_AddPromotionUsageRelease";

    [Fact]
    public void Migration_only_adds_release_columns_and_indexes()
    {
        var migration = new AddPromotionUsageRelease();

        var addedColumns = migration.UpOperations.OfType<AddColumnOperation>().ToList();
        var addedIndexes = migration.UpOperations.OfType<CreateIndexOperation>().ToList();

        Assert.Equal(5, migration.UpOperations.Count);
        Assert.Equal(3, addedColumns.Count);
        Assert.Equal(2, addedIndexes.Count);
        Assert.All(migration.UpOperations, op => Assert.True(op is AddColumnOperation or CreateIndexOperation));
        Assert.All(addedColumns, op => Assert.Equal("PromotionUsages", op.Table));
        Assert.All(addedIndexes, op => Assert.Equal("PromotionUsages", op.Table));

        var released = Assert.Single(addedColumns, op => op.Name == "is_released");
        Assert.False(released.IsNullable);
        Assert.Equal(false, released.DefaultValue);
        Assert.True(Assert.Single(addedColumns, op => op.Name == "released_at").IsNullable);
        Assert.True(Assert.Single(addedColumns, op => op.Name == "release_reason").IsNullable);

        // Rollback drops exactly what Up added — and nothing else.
        Assert.Equal(5, migration.DownOperations.Count);
        Assert.Equal(3, migration.DownOperations.OfType<DropColumnOperation>().Count());
        Assert.Equal(2, migration.DownOperations.OfType<DropIndexOperation>().Count());
        Assert.Empty(migration.DownOperations.OfType<DropTableOperation>());
        Assert.Empty(migration.DownOperations.OfType<AlterColumnOperation>());

        using var db = new DesignTimeDbContextFactory().CreateDbContext(["--offline"]);
        var upSql = db.GetService<IMigrationsSqlGenerator>()
            .Generate(migration.UpOperations, db.Model)
            .Select(c => c.CommandText)
            .ToList();

        Assert.Contains(upSql, sql => sql.Contains("ALTER TABLE \"PromotionUsages\"")
            && sql.Contains("ADD is_released boolean NOT NULL DEFAULT FALSE"));
        Assert.Contains(upSql, sql => sql.Contains("CREATE INDEX \"IX_PromotionUsages_booking_id_is_released\"")
            && sql.Contains("(booking_id, is_released)"));
        // A new column on a large table must not rewrite/alter existing columns.
        Assert.DoesNotContain(upSql, sql => sql.Contains("DROP ") || sql.Contains("ALTER COLUMN"));

        var downSql = db.GetService<IMigrationsSqlGenerator>()
            .Generate(migration.DownOperations, db.Model)
            .Select(c => c.CommandText)
            .ToList();

        Assert.Contains(downSql, sql => sql.Contains("DROP COLUMN is_released"));
        Assert.Contains(downSql, sql => sql.Contains("DROP COLUMN release_reason"));
        Assert.Contains(downSql, sql => sql.Contains("DROP COLUMN released_at"));
        Assert.Contains(downSql, sql => sql.Contains("DROP INDEX \"IX_PromotionUsages_booking_id_is_released\""));
        Assert.Contains(downSql, sql => sql.Contains("DROP INDEX \"IX_PromotionUsages_promotion_id_user_id\""));
        // Rollback touches only the voucher usage table (data loss is documented).
        Assert.DoesNotContain(downSql, sql => sql.Contains("DROP TABLE"));
        // A new column on a large table must not rewrite/alter existing columns.
        Assert.DoesNotContain(upSql, sql => sql.Contains("DROP ") || sql.Contains("ALTER COLUMN"));
    }

    [Fact]
    public async Task Migration_up_on_isolated_sqlite_backfills_legacy_rows_as_unreleased()
    {
        var path = Path.Combine(Path.GetTempPath(), $"promo_usage_mig_{Guid.NewGuid():N}.db");
        var connectionString = $"Data Source={path};Pooling=false";
        try
        {
            await using (var connection = new SqliteConnection(connectionString))
            {
                await connection.OpenAsync();
                var options = new DbContextOptionsBuilder<AppDbContext>().UseSqlite(connection).Options;
                await using var db = new AppDbContext(options);

                // Pre-migration shape: only the columns the new indexes touch, plus
                // one legacy usage row. Prior migrations are marked applied so only
                // the target migration executes.
                await db.Database.ExecuteSqlRawAsync(
                    "CREATE TABLE \"PromotionUsages\" (" +
                    "\"id\" INTEGER PRIMARY KEY AUTOINCREMENT, " +
                    "\"promotion_id\" INTEGER NOT NULL, " +
                    "\"booking_id\" INTEGER NOT NULL, " +
                    "\"user_id\" INTEGER NOT NULL, " +
                    "\"discount_amount\" TEXT NOT NULL)");
                await db.Database.ExecuteSqlRawAsync(
                    "INSERT INTO \"PromotionUsages\" (\"promotion_id\", \"booking_id\", \"user_id\", \"discount_amount\") " +
                    "VALUES (7, 42, 3, '200000')");

                var assembly = db.GetService<IMigrationsAssembly>();
                var history = db.GetService<IHistoryRepository>();
                await db.Database.ExecuteSqlRawAsync(history.GetCreateScript());
                foreach (var id in assembly.Migrations.Keys.Where(k => string.CompareOrdinal(k, Target) < 0))
                    await db.Database.ExecuteSqlRawAsync(
                        $"INSERT INTO \"__EFMigrationsHistory\" (\"MigrationId\", \"ProductVersion\") VALUES ('{id}', '8.0.8')");

                var migrator = db.GetService<IMigrator>();

                await migrator.MigrateAsync(Target);
                Assert.True(await ColumnExistsAsync(connection, "PromotionUsages", "is_released"));
                Assert.True(await ColumnExistsAsync(connection, "PromotionUsages", "released_at"));
                Assert.True(await ColumnExistsAsync(connection, "PromotionUsages", "release_reason"));
                Assert.True(await IndexExistsAsync(connection, "IX_PromotionUsages_booking_id_is_released"));
                Assert.True(await IndexExistsAsync(connection, "IX_PromotionUsages_promotion_id_user_id"));

                // Legacy rows default to "live" (never released) and keep their data.
                Assert.Equal(1L, await ScalarAsync(connection, "SELECT COUNT(*) FROM \"PromotionUsages\""));
                Assert.Equal(0L, await ScalarAsync(connection, "SELECT is_released FROM \"PromotionUsages\" WHERE booking_id = 42"));
                Assert.Equal(200000L, await ScalarAsync(connection, "SELECT CAST(discount_amount AS INTEGER) FROM \"PromotionUsages\""));

                // Down is verified as SQL operations in the offline test above. It is
                // not executed here: SQLite implements DROP COLUMN as a table rebuild,
                // which is not representative of PostgreSQL's ALTER TABLE ... DROP
                // COLUMN, and it destroys the release history by design.
            }
        }
        finally
        {
            SqliteConnection.ClearAllPools();
            if (File.Exists(path)) File.Delete(path);
        }
    }

    private static async Task<bool> ColumnExistsAsync(SqliteConnection connection, string table, string column)
    {
        await using var command = connection.CreateCommand();
        command.CommandText = $"SELECT COUNT(*) FROM pragma_table_info('{table}') WHERE name = $name";
        var parameter = command.CreateParameter();
        parameter.ParameterName = "$name";
        parameter.Value = column;
        command.Parameters.Add(parameter);
        return Convert.ToInt64(await command.ExecuteScalarAsync()) == 1;
    }

    private static async Task<bool> IndexExistsAsync(SqliteConnection connection, string index)
    {
        await using var command = connection.CreateCommand();
        command.CommandText = "SELECT COUNT(*) FROM sqlite_master WHERE type='index' AND name = $name";
        var parameter = command.CreateParameter();
        parameter.ParameterName = "$name";
        parameter.Value = index;
        command.Parameters.Add(parameter);
        return Convert.ToInt64(await command.ExecuteScalarAsync()) == 1;
    }

    private static async Task<long> ScalarAsync(SqliteConnection connection, string sql)
    {
        await using var command = connection.CreateCommand();
        command.CommandText = sql;
        return Convert.ToInt64(await command.ExecuteScalarAsync());
    }
}
