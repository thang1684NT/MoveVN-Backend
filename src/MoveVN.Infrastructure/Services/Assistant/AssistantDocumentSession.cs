using System.Buffers.Binary;
using System.Linq.Expressions;
using System.Text.Json;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Storage;
using Microsoft.Extensions.Logging;
using MoveVN.Domain.Entities;
using MoveVN.Infrastructure.Persistence;
using MoveVN.Infrastructure.Persistence.Mongo;

namespace MoveVN.Infrastructure.Services.Assistant;

// Scoped unit of work. Business changes and document projections enter the same SQL commit.
// All writers serialize by conversation; the Mongo transaction atomically applies each batch.
public sealed class AssistantDocumentSession(AppDbContext db, IAssistantDocuments documents,
    ILogger<AssistantDocumentSession> logger)
{
    private readonly Dictionary<(Type, Guid), (object Value, string? Original)> tracked = [];
    private readonly HashSet<Guid> locked = [];
    private bool active;
    public async Task<List<T>> ListAsync<T>(Expression<Func<T, bool>> filter, CancellationToken ct, AssistantReadOptions? options = null) where T : class
    {
        var rows = await documents.ReadAsync(filter, ct, options);
        foreach (var row in rows) Track(row);
        return rows;
    }
    public async Task<T?> FindAsync<T>(Expression<Func<T, bool>> filter, CancellationToken ct) where T : class =>
        (await ListAsync(filter, ct)).SingleOrDefault();
    public async Task<T> SingleAsync<T>(Expression<Func<T, bool>> filter, CancellationToken ct) where T : class =>
        (await ListAsync(filter, ct)).Single();
    public async Task<bool> AnyAsync<T>(Expression<Func<T, bool>> filter, CancellationToken ct) where T : class =>
        (await documents.ReadAsync(filter, ct, new AssistantReadOptions(Limit: 1))).Count != 0;
    public async Task<int> CountAsync<T>(Expression<Func<T, bool>> filter, CancellationToken ct) where T : class =>
        await documents.CountAsync(filter, ct);
    private static Guid Id(object value) => (Guid)value.GetType().GetProperty("Id")!.GetValue(value)!;
    public void Track(object value) => tracked[(value.GetType(), Id(value))] = (value, MongoAssistantDocuments.Change(value).Json);
    public void Add(object value) => tracked[(value.GetType(), Id(value))] = (value, null);

    public async Task<Transaction> BeginAsync(CancellationToken ct)
    {
        tracked.Clear();
        locked.Clear();
        active = true;
        return new Transaction(this, await db.Database.BeginTransactionAsync(ct));
    }

    public async Task LockAsync(Guid conversationId, CancellationToken ct)
    {
        if (!locked.Add(conversationId)) return;
        if (db.Database.IsRelational())
        {
            if (db.Database.CurrentTransaction == null) throw new InvalidOperationException("Assistant lock requires a transaction.");
            var key = BinaryPrimitives.ReadInt64LittleEndian(conversationId.ToByteArray());
            await db.Database.ExecuteSqlInterpolatedAsync($"SELECT pg_advisory_xact_lock({key})", ct);
        }
        await ReplayAsync(conversationId, ct);
    }

    public async Task SaveChangesAsync(CancellationToken ct = default)
    {
        var own = !active && db.Database.CurrentTransaction == null;
        await using var tx = own ? await db.Database.BeginTransactionAsync(ct) : null;
        var changes = tracked.Values.Where(x => MongoAssistantDocuments.Change(x.Value).Json != x.Original).ToList();
        var groups = changes.GroupBy(x => x.Value is AssistantConversation c ? c.Id :
            (Guid)x.Value.GetType().GetProperty("ConversationId")!.GetValue(x.Value)!);
        foreach (var group in groups.OrderBy(x => x.Key))
        {
            var batch = group.Select(x => MongoAssistantDocuments.Change(x.Value)).ToList();
            // Reject malformed JSON or oversized documents before committing a durable projection.
            foreach (var change in batch)
                if (MongoDB.Bson.BsonExtensionMethods.ToBson(MongoAssistantDocuments.ToBson(change)).Length > 15 * 1024 * 1024)
                    throw new InvalidOperationException("Assistant document exceeds the supported size.");
            await LockAsync(group.Key, ct);
            db.AssistantSyncEvents.Add(new AssistantSyncEvent { ConversationId = group.Key,
                PayloadJson = JsonSerializer.Serialize(batch) });
        }
        await db.SaveChangesAsync(ct);
        foreach (var change in changes) Track(change.Value);
        if (tx != null)
        {
            await tx.CommitAsync(ct);
            await tx.DisposeAsync();
            await FlushAfterCommitAsync(ct);
        }
    }

    private async Task ReplayAsync(Guid conversationId, CancellationToken ct)
    {
        var pending = await db.AssistantSyncEvents.Where(x => x.ConversationId == conversationId).OrderBy(x => x.Id).ToListAsync(ct);
        foreach (var item in pending)
        {
            await documents.ApplyAsync(item.Id, JsonSerializer.Deserialize<List<AssistantDocumentChange>>(item.PayloadJson)!, ct);
            db.AssistantSyncEvents.Remove(item);
        }
        if (pending.Count > 0) await db.SaveChangesAsync(ct);
    }

    private async Task FlushAfterCommitAsync(CancellationToken ct)
    {
        var ids = locked.ToArray();
        locked.Clear();
        tracked.Clear();
        foreach (var id in ids)
        {
            try
            {
                await using var tx = await db.Database.BeginTransactionAsync(ct);
                await LockAsync(id, ct);
                await tx.CommitAsync(ct);
            }
            catch (Exception ex) when (ex is not OperationCanceledException)
            {
                // The SQL commit succeeded. Do not report a failed booking or invite a duplicate action.
                db.ChangeTracker.Clear();
                logger.LogWarning("Assistant Mongo projection pending for {ConversationId} ({ErrorType})", id, ex.GetType().Name);
            }
            finally { locked.Clear(); }
        }
    }

    public async Task SweepAsync(CancellationToken ct)
    {
        var pending = await db.AssistantSyncEvents.AsNoTracking().OrderBy(x => x.Id).Take(100).ToListAsync(ct);
        if (pending.Count > 0)
            logger.LogInformation("Assistant sync backlog sample {Count}, oldest age {AgeSeconds}s", pending.Count,
                (DateTime.UtcNow - pending[0].CreatedAt).TotalSeconds);
        foreach (var id in pending.Select(x => x.ConversationId).Distinct())
        {
            try
            {
                await using var tx = await BeginAsync(ct);
                await LockAsync(id, ct);
                await tx.CommitAsync(ct);
            }
            catch (Exception ex) when (ex is not OperationCanceledException)
            {
                db.ChangeTracker.Clear();
                var rows = await db.AssistantSyncEvents.Where(x => x.ConversationId == id).ToListAsync(ct);
                foreach (var row in rows) row.Attempts++;
                await db.SaveChangesAsync(ct);
                logger.LogWarning("Assistant sync retry {ConversationId} ({ErrorType})", id, ex.GetType().Name);
            }
        }
    }

    public sealed class Transaction(AssistantDocumentSession owner, IDbContextTransaction transaction) : IAsyncDisposable
    {
        public async Task CommitAsync(CancellationToken ct)
        {
            await owner.SaveChangesAsync(ct);
            await transaction.CommitAsync(ct);
            await transaction.DisposeAsync();
            owner.active = false;
            await owner.FlushAfterCommitAsync(ct);
        }
        public async ValueTask DisposeAsync()
        {
            await transaction.DisposeAsync();
            owner.active = false;
            owner.tracked.Clear();
            owner.locked.Clear();
        }
    }
}
