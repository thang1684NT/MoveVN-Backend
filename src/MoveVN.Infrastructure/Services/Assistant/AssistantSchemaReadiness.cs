using System.Data;
using System.Data.Common;
using Microsoft.EntityFrameworkCore;
using MoveVN.Infrastructure.Persistence;

namespace MoveVN.Infrastructure.Services.Assistant;

public enum AssistantSchemaState { Ready, MigrationRequired, Unavailable }

public interface IAssistantSchemaReadiness
{
    Task<AssistantSchemaState> CheckAsync(CancellationToken ct);
}

/// <summary>Read-only deployment gate. Never creates schema or accepts a missing durability ledger.</summary>
public sealed class AssistantSchemaReadiness(AppDbContext db) : IAssistantSchemaReadiness
{
    public const string RequiredMigration = "20261027052603_AssistantV3DurabilityAndPolicyRevisions";

    public async Task<AssistantSchemaState> CheckAsync(CancellationToken ct)
    {
        if (!db.Database.IsNpgsql()) return AssistantSchemaState.Unavailable;
        var connection = db.Database.GetDbConnection();
        var close = connection.State != ConnectionState.Open;
        using var bounded = CancellationTokenSource.CreateLinkedTokenSource(ct);
        bounded.CancelAfter(TimeSpan.FromSeconds(5));
        try
        {
            if (close) await db.Database.OpenConnectionAsync(bounded.Token);
            await using var command = connection.CreateCommand();
            command.CommandTimeout = 5;
            command.CommandText = """
                SELECT to_regclass('"__EFMigrationsHistory"') IS NOT NULL
                  AND to_regclass('assistant_sync_outbox') IS NOT NULL
                  AND to_regclass('assistant_business_links') IS NOT NULL
                  AND NOT EXISTS (
                    SELECT 1 FROM (VALUES
                      ('assistant_operation_receipts', ARRAY['operation_id','actor_id','conversation_id','kind','idempotency_key',
                        'payload_hash','status','turn_sequence','projection_sequence','required_projection_sequence','state_version',
                        'draft_version','attempt_id','lease_until','accepted_at','started_at','deadline_at','completed_at','updated_at',
                        'error_code','outcome','variant','work_class','resource_id','result_document_id','result_json']),
                      ('cms_policy_revisions', ARRAY['page_id','version','snapshot_json','content_hash','recorded_at']),
                      ('"CmsPages"', ARRAY['content_hash','policy_key','policy_scope','effective_from_utc','effective_to_utc','supersedes_page_id']),
                      ('"Bookings"', ARRAY['guard_start_at','guard_until_at','guarded_period']),
                      ('assistant_confirmations', ARRAY['request_hash'])
                    ) required(table_name, columns)
                    CROSS JOIN LATERAL unnest(required.columns) AS needed(column_name)
                    WHERE NOT EXISTS (SELECT 1 FROM pg_attribute a WHERE a.attrelid=to_regclass(required.table_name)
                      AND a.attname=needed.column_name AND a.attnum>0 AND NOT a.attisdropped))
                  AND EXISTS (SELECT 1 FROM pg_constraint WHERE conrelid=to_regclass('"Bookings"')
                    AND conname='bookings_committed_no_overlap' AND contype='x' AND convalidated)
                  AND EXISTS (SELECT 1 FROM pg_constraint WHERE conrelid=to_regclass('"Bookings"')
                    AND conname='bookings_guard_valid' AND contype='c' AND convalidated)
                  AND EXISTS (SELECT 1 FROM pg_trigger WHERE tgrelid=to_regclass('"Bookings"')
                    AND tgname='movevn_booking_guard_sync' AND tgenabled<>'D')
                  AND EXISTS (SELECT 1 FROM pg_trigger WHERE tgrelid=to_regclass('cms_policy_revisions')
                    AND tgname='movevn_policy_revision_immutable' AND tgenabled<>'D')
                  AND EXISTS (SELECT 1 FROM pg_index i JOIN pg_class c ON c.oid=i.indexrelid
                    WHERE i.indrelid=to_regclass('"Payments"') AND c.relname='IX_Payments_idempotency_key'
                      AND i.indisunique AND i.indisvalid AND i.indisready)
                """;
            if (await command.ExecuteScalarAsync(bounded.Token) is not true) return AssistantSchemaState.MigrationRequired;
            // Probe history only after its existence was established; parsing a missing relation itself raises 42P01.
            command.CommandText = "SELECT EXISTS (SELECT 1 FROM \"__EFMigrationsHistory\" WHERE \"MigrationId\"=@migration)";
            var migration = command.CreateParameter();
            migration.ParameterName = "migration";
            migration.Value = RequiredMigration;
            command.Parameters.Add(migration);
            return await command.ExecuteScalarAsync(bounded.Token) is true ? AssistantSchemaState.Ready : AssistantSchemaState.MigrationRequired;
        }
        catch (OperationCanceledException) when (!ct.IsCancellationRequested) { return AssistantSchemaState.Unavailable; }
        catch (DbException) { return AssistantSchemaState.Unavailable; }
        catch (TimeoutException) { return AssistantSchemaState.Unavailable; }
        catch (InvalidOperationException ex) when (ex.InnerException is DbException or TimeoutException)
        { return AssistantSchemaState.Unavailable; } // EF wraps transient connection failures before a command exists.
        finally { if (close && connection.State != ConnectionState.Closed) await db.Database.CloseConnectionAsync(); }
    }
}
