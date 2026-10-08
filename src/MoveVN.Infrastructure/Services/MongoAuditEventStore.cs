using MongoDB.Driver;
using MoveVN.Application.Modules.AuditLogs.Interfaces;
using MoveVN.Domain.Documents;
using MoveVN.Infrastructure.Persistence.Mongo;

namespace MoveVN.Infrastructure.Services;

public sealed class MongoAuditEventStore(MongoDbContext mongo) : IAuditEventStore
{
    public async Task AppendAsync(AuditLogDocument document, CancellationToken ct)
    {
        try { await mongo.AuditLogs.InsertOneAsync(document, cancellationToken: ct); }
        catch (MongoWriteException ex) when (ex.WriteError.Category == ServerErrorCategory.DuplicateKey)
        {
            var stored = await mongo.AuditLogs.Find(d => d.Id == document.Id).FirstOrDefaultAsync(ct);
            if (stored is null || stored.Action != document.Action || stored.EntityType != document.EntityType
                || stored.EntityId != document.EntityId || stored.ActorId != document.ActorId
                || stored.OldValue != document.OldValue || stored.NewValue != document.NewValue
                || stored.ActorName != document.ActorName || stored.ActorRole != document.ActorRole || stored.CorrelationId != document.CorrelationId)
                throw new InvalidOperationException("Audit event identity conflict; delivery requires investigation.", ex);
            // A prior delivery succeeded but its SQL acknowledgement was interrupted.
        }
    }
}
