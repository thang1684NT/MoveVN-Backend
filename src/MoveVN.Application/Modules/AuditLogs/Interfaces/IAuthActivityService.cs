using MoveVN.Application.Modules.AuditLogs.DTOs;

namespace MoveVN.Application.Modules.AuditLogs.Interfaces;

public interface IAuthActivityService
{
    Task<(List<AuthActivityItem> Items, int TotalCount)> GetPagedAsync(
        string? @event, long? userId, DateTime? from, DateTime? to,
        int page, int pageSize, CancellationToken ct = default);
}
