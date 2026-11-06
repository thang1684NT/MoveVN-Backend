using FluentAssertions;
using Microsoft.EntityFrameworkCore.Migrations.Operations;
using MoveVN.Infrastructure.Persistence.Migrations;
using Npgsql;

namespace MoveVN.Tests;

public class AssistantV3BookingGuardPostgresTests
{
    [AssistantPostgresFact]
    public async Task Committed_schedule_excludes_overlap_without_Redis_but_accepts_unpaid_and_late_return_facts()
    {
        var schema = "v3_guard_" + Guid.NewGuid().ToString("N");
        var settings = new NpgsqlConnectionStringBuilder(Environment.GetEnvironmentVariable("ASSISTANT_TEST_DB")) { SearchPath = schema, Pooling = false };
        await using var first = new NpgsqlConnection(settings.ConnectionString); await first.OpenAsync();
        await Run(first, $"CREATE SCHEMA {schema}");
        try
        {
            await Run(first, """
                CREATE TABLE "Bookings"(id bigint PRIMARY KEY,vehicle_id bigint,status text,start_date timestamptz,end_date timestamptz,
                    guard_start_at timestamptz,guard_until_at timestamptz,
                    guarded_period tstzrange GENERATED ALWAYS AS(tstzrange(guard_start_at,guard_until_at,'[)')) STORED);
                CREATE TABLE "CmsPages"(id int PRIMARY KEY,version int,content text,content_hash text);
                CREATE TABLE cms_policy_revisions(page_id int,version int,snapshot_json text,content_hash text,recorded_at timestamptz,PRIMARY KEY(page_id,version));
                """);
            var ddl = new AssistantV3DurabilityAndPolicyRevisions().UpOperations.OfType<SqlOperation>()
                .Single(o => o.Sql.Contains("bookings_committed_no_overlap")).Sql;
            await using (var setup = await first.BeginTransactionAsync())
            {
                await Run(first, ddl);
                await setup.CommitAsync();
            }
            await using var second = new NpgsqlConnection(settings.ConnectionString); await second.OpenAsync();
            await using var tx = await first.BeginTransactionAsync();
            await Run(first, "INSERT INTO \"Bookings\"(id,vehicle_id,status,start_date,end_date) VALUES(1,5,'DepositPaid','2030-01-01T00:00Z','2030-01-02T00:00Z')");
            var raced = Run(second, "INSERT INTO \"Bookings\"(id,vehicle_id,status,start_date,end_date) VALUES(2,5,'Confirmed','2030-01-01T12:00Z','2030-01-03T00:00Z')");
            await tx.CommitAsync();
            var failure = await FluentActions.Awaiting(() => raced).Should().ThrowAsync<PostgresException>();
            failure.Which.SqlState.Should().Be("23P01");
            await Run(first, "INSERT INTO \"Bookings\"(id,vehicle_id,status,start_date,end_date) VALUES(3,5,'Pending','2030-01-01T12:00Z','2030-01-03T00:00Z')");
            await Run(first, "INSERT INTO \"Bookings\"(id,vehicle_id,status,start_date,end_date) VALUES(4,5,'Confirmed','2030-01-02T01:00Z','2030-01-03T00:00Z')");
            // Recording a physical return/status never extends the contracted schedule into booking 4.
            await Run(first, "UPDATE \"Bookings\" SET status='Returning' WHERE id=1");
            await Run(first, "UPDATE \"Bookings\" SET status='Returned' WHERE id=1");
        }
        finally { await Run(first, $"DROP SCHEMA {schema} CASCADE"); }
    }
    private static async Task Run(NpgsqlConnection connection, string sql)
    {
        await using var command = new NpgsqlCommand(sql, connection) { CommandTimeout = 15 };
        await command.ExecuteNonQueryAsync();
    }
}
