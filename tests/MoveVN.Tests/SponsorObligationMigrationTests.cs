using Microsoft.Data.Sqlite;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Infrastructure;
using Microsoft.EntityFrameworkCore.Migrations;
using Microsoft.EntityFrameworkCore.Storage;
using MoveVN.Infrastructure.Persistence;

namespace MoveVN.Tests;

// Verifies the sponsor_obligations migration applies and rolls back cleanly.
// Runs against an isolated Sqlite FILE in TEMP (deleted afterwards) with all
// prior migrations pre-marked as applied, so only AddSponsorObligations runs.
// No production, shared, or local-dev database is contacted.
public class SponsorObligationMigrationTests
{
    private const string Target = "20261016193233_AddSponsorObligations";
    private const string Previous = "20261016130104_EnforceViolationVehicleHold";

    private static DbContextOptions<AppDbContext> Options(SqliteConnection connection)
        => new DbContextOptionsBuilder<AppDbContext>().UseSqlite(connection).Options;

    private static async Task MarkHistoryExceptTargetAsync(AppDbContext db)
    {
        var assembly = db.GetService<IMigrationsAssembly>();
        var history = db.GetService<IHistoryRepository>();
        await db.Database.ExecuteSqlRawAsync(history.GetCreateScript());
        // Mark only migrations BEFORE the target as applied, so MigrateAsync(Target)
        // applies exactly AddSponsorObligations even when later migrations exist.
        foreach (var id in assembly.Migrations.Keys.Where(k => string.CompareOrdinal(k, Target) < 0))
            await db.Database.ExecuteSqlRawAsync(
                $"INSERT INTO \"__EFMigrationsHistory\" (\"MigrationId\", \"ProductVersion\") VALUES ('{id}', '8.0.8')");
    }

    private static async Task<bool> TableExistsAsync(AppDbContext db)
    {
        var connection = db.Database.GetDbConnection();
        await using var command = connection.CreateCommand();
        command.CommandText = "SELECT COUNT(*) FROM sqlite_master WHERE type='table' AND name='sponsor_obligations'";
        return Convert.ToInt32(await command.ExecuteScalarAsync()) == 1;
    }

    [Fact]
    public async Task Migration_Up_CreatesTable_Down_RemovesTable_UpAgain_Restores()
    {
        var path = Path.Combine(Path.GetTempPath(), $"sponsor_mig_{Guid.NewGuid():N}.db");
        var connectionString = $"Data Source={path};Pooling=false";
        try
        {
            await using (var connection = new SqliteConnection(connectionString))
            {
                await connection.OpenAsync();
                await using var db = new AppDbContext(Options(connection));
                await MarkHistoryExceptTargetAsync(db);
                var migrator = db.GetService<IMigrator>();

                await migrator.MigrateAsync(Target);
                Assert.True(await TableExistsAsync(db));

                await migrator.MigrateAsync(Previous);
                Assert.False(await TableExistsAsync(db));

                await migrator.MigrateAsync(Target);
                Assert.True(await TableExistsAsync(db));
            }
        }
        finally
        {
            if (File.Exists(path))
                File.Delete(path);
        }
    }
}
