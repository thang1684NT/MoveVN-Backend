using MoveVN.Domain.Entities;

namespace MoveVN.Application.Interfaces;

public interface IAuditLogRepository
{
    Task AddAsync(AuditLog log, CancellationToken ct = default);
    Task<(List<AuditLog> Items, int TotalCount)> GetPagedAsync(
        string? entityType, string? action, DateTime? from, DateTime? to,
        int page, int pageSize, CancellationToken ct = default);
}
