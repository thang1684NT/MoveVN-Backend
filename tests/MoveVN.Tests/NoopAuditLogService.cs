using MoveVN.Application.Modules.AuditLogs.Interfaces;
using MoveVN.Domain.Documents;

namespace MoveVN.Tests;

internal sealed class NoopAuditLogService : IAuditLogService
{
    public Task LogAsync(long? actorId, string actorRole, string action, string entityType, long? entityId,
        object? oldValue = null, object? newValue = null, string? ipAddress = null, CancellationToken ct = default)
        => Task.CompletedTask;

    public Task<(List<AuditLogDocument> Items, int TotalCount)> GetPagedAsync(
        string? entityType, string? action, DateTime? from, DateTime? to,
        int page, int pageSize, CancellationToken ct = default)
        => Task.FromResult((new List<AuditLogDocument>(), 0));
}