using MoveVN.Application.Common.Models;
using MoveVN.Application.Modules.Notifications.DTOs;

namespace MoveVN.Application.Modules.Notifications.Interfaces;

public interface INotificationLogRepository
{
    Task<PagedResult<EmailLogListItemResponse>> GetEmailsAsync(string? keyword, string? status, string? emailType, long? emailAccountId, DateTime? start, DateTime? endExclusive, int page, int pageSize, CancellationToken ct);
    Task<EmailLogDetailResponse?> GetEmailAsync(long id, bool includeContent, CancellationToken ct);
    Task<PagedResult<InAppNotificationLogListItemResponse>> GetInAppAsync(string? keyword, string? type, string? channel, bool? isRead, DateTime? start, DateTime? endExclusive, int page, int pageSize, CancellationToken ct);
}

public interface INotificationLogService
{
    Task<PagedResult<EmailLogListItemResponse>> GetEmailsAsync(string? keyword, string? status, string? emailType, long? emailAccountId, DateTime? fromDate, DateTime? toDate, int page, int pageSize, CancellationToken ct);
    Task<EmailLogDetailResponse?> GetEmailAsync(long id, CancellationToken ct);
    Task<EmailLogDetailResponse?> RevealEmailAsync(long id, string pin, CancellationToken ct);
    Task<PagedResult<InAppNotificationLogListItemResponse>> GetInAppAsync(string? keyword, string? type, string? channel, bool? isRead, DateTime? fromDate, DateTime? toDate, int page, int pageSize, CancellationToken ct);
}

public sealed class NotificationLogDateException() : Exception("fromDate must be earlier than or equal to toDate.");
