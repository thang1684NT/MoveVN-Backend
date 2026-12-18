using System.Buffers.Binary;
using System.Linq.Expressions;
using System.Text.Json;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Storage;
using Microsoft.Extensions.Logging;
using MoveVN.Domain.Entities;
using MoveVN.Infrastructure.Persistence;
using MoveVN.Infrastructure.Persistence.Mongo;
using MoveVN.Application.Modules.Assistant;

namespace MoveVN.Infrastructure.Services.Assistant;

// Scoped unit of work. Business changes and document projections enter the same SQL commit.
// All writers serialize by conversation; the Mongo transaction atomically applies each batch.
public sealed class AssistantDocumentSession(AppDbContext db, IAssistantDocuments documents,
    ILogger<AssistantDocumentSession> logger, AssistantOutboxPayloadProtector? protector = null, IAssistantEvents? assistantEvents = null)
{
    private readonly Dictionary<(Type, Guid), (object Value, string? Original)> tracked = [];
    private readonly HashSet<Guid> locked = [];
    private readonly List<(long UserId, Guid ConversationId, string Status)> completedNotifications = [];
    private bool active;
    private bool projecting;
    private bool allowQuarantined;
    private AssistantConversationSnapshot? cachedSnapshot;
    private Guid cachedSnapshotId;
    public bool ProjectionPending { get; private set; }
    private bool HasReceipts => db.Model.FindEntityType(typeof(AssistantOperationReceipt)) != null;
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
        completedNotifications.Clear();
        cachedSnapshot = null;
        cachedSnapshotId = default;
        active = true;
        ProjectionPending = false;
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
        using var recovery = CancellationTokenSource.CreateLinkedTokenSource(ct);
        recovery.CancelAfter(TimeSpan.FromSeconds(5));
        try
        {
            await ReplayAsync(conversationId, recovery.Token);
            await EnsureProjectionAsync(conversationId, recovery.Token);
            await ValidateAttemptAsync(conversationId, recovery.Token);
        }
        catch (OperationCanceledException) when (!ct.IsCancellationRequested)
        { throw new AssistantProviderException("AI_STATE_SYNC_PENDING"); }
        catch (Exception ex) when (ex is MongoDB.Driver.MongoException or IOException or TimeoutException or JsonException)
        { throw new AssistantProviderException("AI_STATE_SYNC_PENDING"); }
    }

    private async Task EnsureProjectionAsync(Guid conversationId, CancellationToken ct)
    {
        // The flush path runs ReplayAsync immediately before this and reads back right after its
        // own Mongo transaction; that plain read can transiently lag one event behind the applied
        // sequence, so a strict check here would falsely fail a write that actually succeeded.
        if (!HasReceipts || projecting) return;
        var required = await db.AssistantOperationReceipts.AsNoTracking().Where(x => x.ConversationId == conversationId)
            .Select(x => (long?)x.ProjectionSequence).MaxAsync(ct) ?? 0;
        if (required == 0) return;
        var snapshot = await CachedSnapshotAsync(conversationId, ct);
        if (snapshot.Conversation.AppliedThroughSequence < required)
        {
            logger.LogWarning("Assistant projection gap for {ConversationId}: applied {Applied} < required {Required}",
                conversationId, snapshot.Conversation.AppliedThroughSequence, required);
            throw new AssistantProviderException("AI_STATE_SYNC_PENDING");
        }
    }

    private async Task ValidateAttemptAsync(Guid conversationId, CancellationToken ct)
    {
        var turn = AssistantTurnExecution.Current;
        if (projecting || turn == null || turn.ConversationId != conversationId || !HasReceipts) return;
        if (turn.V3Disabled) throw new AssistantProviderException("AI_V3_DISABLED");
        if (turn.IsV3 && db.Model.FindEntityType(typeof(FeatureFlag)) != null)
        {
            var flags = await db.FeatureFlags.AsNoTracking().Where(x => x.FlagKey == AssistantRolloutService.V3Flag || x.FlagKey == AssistantRolloutService.KillFlag).ToListAsync(ct);
            if (flags.Any(x => x.FlagKey == AssistantRolloutService.KillFlag && x.IsEnabled)
                || !flags.Any(x => x.FlagKey == AssistantRolloutService.V3Flag && x.IsEnabled))
                throw new AssistantProviderException("AI_V3_DISABLED");
        }
        var receipt = await db.AssistantOperationReceipts.AsNoTracking().SingleOrDefaultAsync(x => x.OperationId == turn.MessageId, ct);
        if (receipt == null || receipt.AttemptId != turn.AttemptId || receipt.Status != "Processing"
            || receipt.LeaseUntil <= DateTime.UtcNow || receipt.DeadlineAt <= DateTime.UtcNow
            || await db.AssistantOperationReceipts.AsNoTracking().AnyAsync(x => x.ConversationId == conversationId && x.Kind == "turn"
                && x.TurnSequence < turn.TurnSequence && (x.Status == "Accepted" || x.Status == "Processing" || x.Status == "Committed"), ct))
            throw new AssistantProviderException("AI_STALE_ATTEMPT");
    }

    public async Task AssertTurnAsync(Guid conversationId, long userId, CancellationToken ct)
    {
        await LockAsync(conversationId, ct);
        await ValidateAttemptAsync(conversationId, ct);
        var turn = AssistantTurnExecution.Current;
        if (turn == null || turn.ConversationId != conversationId) return;
        if (turn.UserId != userId) throw new AssistantProviderException("AI_STALE_ATTEMPT");
        var snapshot = await CachedSnapshotAsync(conversationId, ct);
        if (snapshot.Conversation.StateVersion != turn.StateVersion
            || (turn.DraftVersion.HasValue && snapshot.Draft?.Version != turn.DraftVersion))
            throw new AssistantProviderException("AI_STALE_CONTEXT");
    }

    public async Task<AssistantConversationSnapshot> ReadySnapshotAsync(Guid conversationId, CancellationToken ct)
    {
        await LockAsync(conversationId, ct);
        await EnsureProjectionAsync(conversationId, ct);
        return await CachedSnapshotAsync(conversationId, ct);
    }

    private async Task<AssistantConversationSnapshot> CachedSnapshotAsync(Guid conversationId, CancellationToken ct)
    {
        // The advisory lock held by the ambient transaction serializes writers, so a snapshot
        // fetched earlier in the same transaction is still current. Only our own ApplyAsync
        // (ReplayAsync) changes documents mid-transaction, and it invalidates the cache.
        if (cachedSnapshot != null && cachedSnapshotId == conversationId) return cachedSnapshot;
        cachedSnapshot = await documents.SnapshotAsync(conversationId, ct)
            ?? throw new AssistantProviderException("AI_STATE_SYNC_PENDING");
        cachedSnapshotId = conversationId;
        return cachedSnapshot;
    }

    public async Task SaveChangesAsync(CancellationToken ct = default)
    {
        var own = !active && db.Database.CurrentTransaction == null;
        await using var tx = own ? await db.Database.BeginTransactionAsync(ct) : null;
        var changes = tracked.Values.Where(x => MongoAssistantDocuments.Change(x.Value).Json != x.Original).ToList();
        var groups = changes.GroupBy(x => x.Value is AssistantConversation c ? c.Id :
            (Guid)x.Value.GetType().GetProperty("ConversationId")!.GetValue(x.Value)!);
        var events = new List<AssistantSyncEvent>();
        foreach (var group in groups.OrderBy(x => x.Key))
        {
            var batch = group.Select(x => MongoAssistantDocuments.Change(x.Value)).ToList();
            // Reject malformed JSON or oversized documents before committing a durable projection.
            foreach (var change in batch)
                if (MongoDB.Bson.BsonExtensionMethods.ToBson(MongoAssistantDocuments.ToBson(change)).Length > 256 * 1024)
                    throw new InvalidOperationException("Assistant document exceeds the supported size.");
            await LockAsync(group.Key, ct);
            var json = JsonSerializer.Serialize(batch);
            if (System.Text.Encoding.UTF8.GetByteCount(json) > 1024 * 1024) throw new AssistantProviderException("AI_INPUT_TOO_LARGE");
            var sync = new AssistantSyncEvent { ConversationId = group.Key, PayloadJson = protector?.Protect(json) ?? json };
            db.AssistantSyncEvents.Add(sync);
            events.Add(sync);
        }
        await db.SaveChangesAsync(ct);
        if (HasReceipts && events.Count > 0)
        {
            var ambientTurn = AssistantTurnExecution.Current;
            if (ambientTurn != null && events.Any(x => x.ConversationId == ambientTurn.ConversationId))
                await db.AssistantOperationReceipts.SingleOrDefaultAsync(x => x.OperationId == ambientTurn.MessageId, ct);
            foreach (var entry in db.ChangeTracker.Entries<AssistantOperationReceipt>())
            {
                var sync = events.LastOrDefault(x => x.ConversationId == entry.Entity.ConversationId);
                if (sync != null && (entry.Entity.ProjectionSequence <= 0 || entry.Entity.OperationId == ambientTurn?.MessageId))
                    entry.Entity.ProjectionSequence = sync.Id;
            }
            await db.SaveChangesAsync(ct);
        }
        foreach (var change in changes) Track(change.Value);
        if (tx != null)
        {
            await tx.CommitAsync(ct);
            await tx.DisposeAsync();
            await FlushAfterCommitAsync();
        }
    }

    private async Task ReplayAsync(Guid conversationId, CancellationToken ct)
    {
        var pending = await db.AssistantSyncEvents.Where(x => x.ConversationId == conversationId).OrderBy(x => x.Id).ToListAsync(ct);
        foreach (var item in pending)
        {
            if (!allowQuarantined && item.CreatedAt < DateTime.UtcNow.AddHours(-24)) throw new AssistantProviderException("AI_STATE_SYNC_PENDING");
            var json = protector?.Unprotect(item.PayloadJson) ?? item.PayloadJson;
            List<AssistantDocumentChange> batch;
            try { batch = JsonSerializer.Deserialize<List<AssistantDocumentChange>>(json) ?? throw new JsonException(); }
            catch (JsonException) { throw new AssistantProviderException("AI_STATE_SYNC_PENDING"); }
            Exception? last = null;
            for (var attempt = 0; attempt < 3; attempt++)
            {
                try
                {
                    await documents.ApplyAsync(item.Id, batch, ct);
                    cachedSnapshot = null; // AppliedThroughSequence changed; a cached snapshot would be stale.
                    cachedSnapshotId = default;
                    last = null; break;
                }
                catch (Exception ex) when (ex is IOException or MongoDB.Driver.MongoException or TimeoutException) { last = ex; }
            }
            if (last != null)
            {
                logger.LogWarning(last, "Assistant sync apply failed for {ConversationId} after retries", conversationId);
                throw new AssistantProviderException("AI_STATE_SYNC_PENDING");
            }
            if (HasReceipts)
            {
                var completed = await db.AssistantOperationReceipts.Where(x => x.ConversationId == conversationId
                    && (x.Kind == "turn" || x.ResultDocumentId != null) && x.Status == "Committed"
                    && x.ProjectionSequence > 0 && x.ProjectionSequence <= item.Id).ToListAsync(ct);
                foreach (var receipt in completed)
                {
                    receipt.Status = receipt.Outcome == "cancelled" ? "Cancelled" : receipt.ErrorCode == null ? "Completed" : "Failed";
                    receipt.CompletedAt = DateTime.UtcNow;
                    receipt.UpdatedAt = DateTime.UtcNow;
                    if (receipt.Kind == "turn" && receipt.ActorId > 0)
                        completedNotifications.Add((receipt.ActorId, receipt.ConversationId, receipt.Status));
                }
            }
            db.AssistantSyncEvents.Remove(item);
        }
        if (pending.Count > 0) await db.SaveChangesAsync(ct);
    }

    private async Task FlushAfterCommitAsync()
    {
        // The SQL commit is already durable. A browser timeout must not cancel
        // its projection or make the HTTP acknowledgement wait on Mongo retries.
        // Unfinished events remain in the outbox for the worker to replay.
        using var projection = new CancellationTokenSource(TimeSpan.FromSeconds(3));
        var ct = projection.Token;
        var ids = locked.ToArray();
        locked.Clear();
        tracked.Clear();
        foreach (var id in ids)
        {
            try
            {
                projecting = true;
                await using var tx = await db.Database.BeginTransactionAsync(ct);
                await LockAsync(id, ct);
                await tx.CommitAsync(ct);
            }
            catch (Exception ex)
            {
                // The SQL commit succeeded. Do not report a failed booking or invite a duplicate action.
                db.ChangeTracker.Clear();
                ProjectionPending = true;
                logger.LogWarning(ex, "Assistant Mongo projection pending for {ConversationId}", id);
            }
            finally { locked.Clear(); projecting = false; }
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
                if (assistantEvents != null && completedNotifications.Count > 0)
                {
                    var notifications = completedNotifications.ToArray();
                    completedNotifications.Clear();
                    foreach (var notification in notifications)
                        await assistantEvents.PublishAsync(notification.UserId, notification.ConversationId, notification.Status, ct);
                }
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

    public async Task RecoverAsync(Guid conversationId, CancellationToken ct)
    {
        allowQuarantined = true;
        try
        {
            await using var transaction = await BeginAsync(ct);
            await LockAsync(conversationId, ct);
            await transaction.CommitAsync(ct);
        }
        finally { allowQuarantined = false; }
    }

    public sealed class Transaction(AssistantDocumentSession owner, IDbContextTransaction transaction) : IAsyncDisposable
    {
        public async Task CommitAsync(CancellationToken ct)
        {
            await owner.SaveChangesAsync(ct);
            await transaction.CommitAsync(ct);
            await transaction.DisposeAsync();
            owner.active = false;
            await owner.FlushAfterCommitAsync();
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
