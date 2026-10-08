using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Logging;
using MoveVN.Application.Modules.AuditLogs.Interfaces;
using MoveVN.Domain.Documents;
using MoveVN.Domain.Entities;
using MoveVN.Infrastructure.Persistence;

namespace MoveVN.Infrastructure.Services;

public sealed class AuditOutboxDispatcher(AppDbContext db, IAuditEventStore store, ILogger<AuditOutboxDispatcher> logger)
{
    public async Task ImportLegacyBatchAsync(CancellationToken ct)
    {
        var logs = await db.AuditLogs.AsNoTracking().Where(l => !db.AuditOutboxEvents.Any(e => e.LegacyAuditId == l.Id))
            .OrderBy(l => l.Id).Take(100).ToListAsync(ct);
        if (logs.Count == 0) return;
        var ids = logs.Select(l => l.ActorId).Where(id => id is > 0).Select(id => id!.Value).Distinct().ToArray();
        var names = await db.Users.AsNoTracking().Where(u => ids.Contains(u.Id)).ToDictionaryAsync(u => u.Id, u => u.FullName, ct);
        foreach (var log in logs)
        {
            var id = Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes($"legacy-sql-audit:{log.Id}")).AsSpan(0, 12)).ToLowerInvariant();
            db.Enqueue(new AuditLogDocument { Id = id, ActorId = log.ActorId, ActorName = names.GetValueOrDefault(log.ActorId ?? 0),
                ActorRole = log.ActorRole ?? "System", Action = log.Action, EntityType = log.EntityType, EntityId = log.EntityId,
                OldValue = log.OldValue, NewValue = log.NewValue, IpAddress = log.IpAddress, UserAgent = log.UserAgent,
                Timestamp = log.CreatedAt, Source = "LegacySQL", Outcome = "LegacyUnknown" }, log.Id);
        }
        try { await db.SaveChangesAsync(ct); }
        catch (DbUpdateException ex) when (ex.InnerException is Npgsql.PostgresException { SqlState: "23505" })
        { db.ChangeTracker.Clear(); logger.LogInformation("Another worker imported this audit batch."); }
    }

    public async Task<int> DeliverBatchAsync(CancellationToken ct)
    {
        var now = DateTime.UtcNow;
        var batch = await db.AuditOutboxEvents.Where(e => e.DeliveredAt == null && (e.NextAttemptAt == null || e.NextAttemptAt <= now))
            .OrderBy(e => e.Id).Take(100).ToListAsync(ct);
        var delivered = 0;
        foreach (var item in batch)
        {
            var payload = item.Payload;
            try
            {
                var doc = JsonSerializer.Deserialize<AuditLogDocument>(item.Payload) ?? throw new InvalidOperationException("Empty audit payload.");
                await store.AppendAsync(doc, ct);
                item.DeliveredAt = DateTime.UtcNow; item.LastError = null; item.NextAttemptAt = null;
                item.Payload = ""; // MongoDB holds history; SQL keeps only delivery bookkeeping after acknowledgement.
                // Keep payload until acknowledgement is durable; retries keep the same Mongo _id.
                await db.SaveChangesAsync(ct); delivered++;
            }
            catch (Exception ex) when (ex is not OperationCanceledException)
            {
                item.DeliveredAt = null; item.Attempts++;
                item.Payload = payload;
                item.LastError = ex.GetType().Name;
                item.NextAttemptAt = DateTime.UtcNow.AddSeconds(Math.Min(300, 5 * Math.Pow(2, Math.Min(item.Attempts, 6))));
                logger.LogError(ex, "Audit event {EventId} remains queued for MongoDB delivery", item.Id);
                await db.SaveChangesAsync(ct);
                if (ex is MongoDB.Driver.MongoException or TimeoutException) break;
            }
        }
        return delivered;
    }
}
