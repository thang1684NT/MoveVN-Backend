using Microsoft.EntityFrameworkCore;
using MoveVN.Application.Interfaces;
using MoveVN.Application.Common.Models;
using MoveVN.Domain.Entities;
using MoveVN.Application.Modules.Notifications;

namespace MoveVN.Infrastructure.Persistence.Repositories;

public class NotificationRepository : INotificationRepository
{
    private readonly AppDbContext _context;

    public NotificationRepository(AppDbContext context)
    {
        _context = context;
    }

    public async Task<PagedResult<Notification>> GetMineAsync(long userId, bool unreadOnly, int page, int pageSize, CancellationToken ct, string? category = null)
    {
        var query = _context.Notifications.AsNoTracking()
            .Where(n => n.UserId == userId && (n.Channel == "InApp" || n.Channel == "Both") && (!unreadOnly || !n.IsRead));
        if (category is not null) query = query.Where(NotificationCategories.Matches(category));
        return new PagedResult<Notification>
        {
            Page = page, PageSize = pageSize,
            TotalCount = await query.CountAsync(ct),
            Items = await query.OrderByDescending(n => n.CreatedAt).ThenByDescending(n => n.Id)
                .Skip((page - 1) * pageSize).Take(pageSize).ToListAsync(ct)
        };
    }

    public Task<int> GetUnreadCountAsync(long userId, CancellationToken ct)
        => _context.Notifications.CountAsync(n => n.UserId == userId && !n.IsRead
            && (n.Channel == "InApp" || n.Channel == "Both"), ct);

    public async Task<int> MarkAllReadAsync(long userId, DateTime readAt, CancellationToken ct)
    {
        var unread = await _context.Notifications.Where(n => n.UserId == userId && !n.IsRead
            && (n.Channel == "InApp" || n.Channel == "Both")).ToListAsync(ct);
        foreach (var item in unread) { item.IsRead = true; item.ReadAt = readAt; }
        if (unread.Count > 0) await _context.SaveChangesAsync(ct);
        return unread.Count;
    }

    public Task<Notification?> GetByUserAsync(long id, long userId, CancellationToken cancellationToken = default)
        => _context.Notifications.FirstOrDefaultAsync(x => x.Id == id && x.UserId == userId, cancellationToken);

    public Task<Notification?> GetByDeduplicationKeyAsync(long userId, string deduplicationKey, CancellationToken cancellationToken = default)
        => _context.Notifications.FirstOrDefaultAsync(
            x => x.UserId == userId && x.DeduplicationKey == deduplicationKey,
            cancellationToken);

    public Task<NotificationPreference?> GetPreferenceByUserIdAsync(long userId, CancellationToken cancellationToken = default)
        => _context.NotificationPreferences.AsNoTracking().FirstOrDefaultAsync(x => x.UserId == userId, cancellationToken);

    public async Task<Notification> AddOrGetAsync(Notification notification, CancellationToken ct)
    {
        await _context.Notifications.AddAsync(notification, ct);
        try { await _context.SaveChangesAsync(ct); }
        catch (DbUpdateException) when (notification.DeduplicationKey is not null)
        {
            _context.Entry(notification).State = EntityState.Detached;
            var existing = await GetByDeduplicationKeyAsync(notification.UserId, notification.DeduplicationKey, ct);
            if (existing is not null) return existing;
            throw;
        }
        return notification;
    }

    public Task<int> SaveChangesAsync(CancellationToken cancellationToken = default)
        => _context.SaveChangesAsync(cancellationToken);
}
