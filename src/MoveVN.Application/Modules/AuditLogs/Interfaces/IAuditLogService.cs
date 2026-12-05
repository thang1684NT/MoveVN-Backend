namespace MoveVN.Application.Modules.AuditLogs.Interfaces;

public interface IAuditLogService
{
    // Aggregate writers supply one complete before/after record instead of partial save records.
    IDisposable? SuppressAutomaticCapture(string entityType, long entityId) => null;

    Task LogAsync(long? actorId, string actorRole, string action,
                  string entityType, long? entityId,
                  object? oldValue = null, object? newValue = null,
                  string? ipAddress = null, CancellationToken ct = default);

    Task<(List<MoveVN.Domain.Documents.AuditLogDocument> Items, int TotalCount)> GetPagedAsync(
        string? entityType, string? action, DateTime? from, DateTime? to,
        int page, int pageSize, CancellationToken ct = default);
}
