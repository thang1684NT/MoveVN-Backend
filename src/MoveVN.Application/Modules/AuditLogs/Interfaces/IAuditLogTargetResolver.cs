using MoveVN.Domain.Documents;

namespace MoveVN.Application.Modules.AuditLogs.Interfaces;

public interface IAuditLogTargetResolver
{
    Task<IReadOnlyDictionary<(string EntityType, long EntityId), string>> ResolveAsync(
        IReadOnlyCollection<AuditLogDocument> logs, CancellationToken ct = default);
}
