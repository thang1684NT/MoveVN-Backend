using MoveVN.Domain.Entities;
using MoveVN.Application.Common.Models;

namespace MoveVN.Application.Interfaces;

public interface INotificationRepository
{
    Task<PagedResult<Notification>> GetMineAsync(long userId, bool unreadOnly, int page, int pageSize, CancellationToken ct, string? category = null);
    Task<int> GetUnreadCountAsync(long userId, CancellationToken ct);
    Task<int> MarkAllReadAsync(long userId, DateTime readAt, CancellationToken ct);
    Task<Notification> AddOrGetAsync(Notification notification, CancellationToken ct);
    Task<Notification?> GetByUserAsync(long id, long userId, CancellationToken cancellationToken = default);
    Task<Notification?> GetByDeduplicationKeyAsync(long userId, string deduplicationKey, CancellationToken cancellationToken = default);
    Task<NotificationPreference?> GetPreferenceByUserIdAsync(long userId, CancellationToken cancellationToken = default);
    Task<int> SaveChangesAsync(CancellationToken cancellationToken = default);
}
