using MoveVN.Domain.Documents;

namespace MoveVN.Application.Modules.AuditLogs.Interfaces;

public interface IAuditEventStore
{
    Task AppendAsync(AuditLogDocument document, CancellationToken ct);
}
