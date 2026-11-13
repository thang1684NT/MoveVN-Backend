using Microsoft.EntityFrameworkCore;
using MoveVN.Application.Common.Models;
using MoveVN.Application.Modules.Notifications.DTOs;
using MoveVN.Application.Modules.Notifications.Interfaces;
using MoveVN.Infrastructure.Persistence;

namespace MoveVN.Infrastructure.Persistence.Repositories;

public sealed class NotificationLogRepository(AppDbContext context) : INotificationLogRepository
{
    private readonly AppDbContext _context = context;
    public async Task<PagedResult<EmailLogListItemResponse>> GetEmailsAsync(string? keyword, string? status, string? emailType, long? emailAccountId, DateTime? start, DateTime? endExclusive, int page, int pageSize, CancellationToken cancellationToken)
    {
        var query = _context.EmailLogs.AsNoTracking();

        if (!string.IsNullOrWhiteSpace(keyword))
        {
            var normalizedKeyword = keyword.Trim().ToLowerInvariant();
            query = query.Where(log =>
                log.RecipientEmail.ToLower().Contains(normalizedKeyword)
                || (log.RecipientName != null && log.RecipientName.ToLower().Contains(normalizedKeyword))
                || log.Subject.ToLower().Contains(normalizedKeyword)
                || log.EmailType.ToLower().Contains(normalizedKeyword));
        }

        if (!string.IsNullOrWhiteSpace(status))
        {
            var normalizedStatus = status.Trim();
            query = query.Where(log => log.Status == normalizedStatus);
        }

        if (!string.IsNullOrWhiteSpace(emailType))
        {
            var normalizedEmailType = emailType.Trim();
            query = query.Where(log => log.EmailType == normalizedEmailType);
        }

        if (emailAccountId.HasValue)
        {
            query = query.Where(log => log.EmailAccountId == emailAccountId.Value);
        }

        if (start.HasValue)
        {
            query = query.Where(log => log.CreatedAt >= start.Value);
        }

        if (endExclusive.HasValue)
        {
            query = query.Where(log => log.CreatedAt < endExclusive.Value);
        }

        var totalCount = await query.CountAsync(cancellationToken);
        var items = await query
            .OrderByDescending(log => log.CreatedAt)
            .Skip((Math.Max(page, 1) - 1) * Math.Clamp(pageSize, 1, 50))
            .Take(Math.Clamp(pageSize, 1, 50))
            .Select(log => new EmailLogListItemResponse
            {
                Id = log.Id,
                EmailType = log.EmailType,
                RecipientEmail = log.RecipientEmail,
                RecipientName = log.RecipientName,
                Subject = log.Subject,
                Status = log.Status,
                AttemptCount = log.AttemptCount,
                MaxAttempts = log.MaxAttempts,
                HasContent = log.ContentPreview != null && log.ContentPreview != "",
                LastError = log.LastError,
                EmailAccountId = log.EmailAccountId,
                EmailAccountCode = log.EmailAccount != null ? log.EmailAccount.Code : null,
                FromEmail = log.EmailAccount != null ? log.EmailAccount.FromEmail : null,
                CreatedAt = log.CreatedAt,
                SentAt = log.SentAt
            })
            .ToListAsync(cancellationToken);

        return new PagedResult<EmailLogListItemResponse>
        {
            Items = items,
            TotalCount = totalCount,
            Page = Math.Max(page, 1),
            PageSize = Math.Clamp(pageSize, 1, 50)
        };
    }

    public async Task<EmailLogDetailResponse?> GetEmailAsync(long id, bool includeContent, CancellationToken cancellationToken)
    {
        return await _context.EmailLogs
            .AsNoTracking()
            .Where(log => log.Id == id)
            .Select(log => new EmailLogDetailResponse
            {
                Id = log.Id,
                EmailType = log.EmailType,
                RecipientEmail = log.RecipientEmail,
                RecipientName = log.RecipientName,
                Subject = log.Subject,
                Status = log.Status,
                AttemptCount = log.AttemptCount,
                MaxAttempts = log.MaxAttempts,
                HasContent = log.ContentPreview != null && log.ContentPreview != "",
                LastError = log.LastError,
                EmailAccountId = log.EmailAccountId,
                EmailAccountCode = log.EmailAccount != null ? log.EmailAccount.Code : null,
                FromEmail = log.EmailAccount != null ? log.EmailAccount.FromEmail : null,
                CreatedAt = log.CreatedAt,
                SentAt = log.SentAt,
                ContentPreview = includeContent ? log.ContentPreview : null,
                UpdatedAt = log.UpdatedAt,
                NextAttemptAt = log.NextAttemptAt,
                ProcessingStartedAt = log.ProcessingStartedAt
            })
            .FirstOrDefaultAsync(cancellationToken);
    }

    public async Task<PagedResult<InAppNotificationLogListItemResponse>> GetInAppAsync(string? keyword, string? type, string? channel, bool? isRead, DateTime? start, DateTime? endExclusive, int page, int pageSize, CancellationToken cancellationToken)
    {
        var query = from notification in _context.Notifications.AsNoTracking()
                    join user in _context.Users.AsNoTracking() on notification.UserId equals user.Id
                    select new { notification, user };

        if (!string.IsNullOrWhiteSpace(keyword))
        {
            var normalizedKeyword = keyword.Trim().ToLowerInvariant();
            query = query.Where(row =>
                row.notification.Title.ToLower().Contains(normalizedKeyword)
                || row.notification.Body.ToLower().Contains(normalizedKeyword)
                || row.notification.Type.ToLower().Contains(normalizedKeyword)
                || row.user.Email.ToLower().Contains(normalizedKeyword)
                || row.user.FullName.ToLower().Contains(normalizedKeyword));
        }

        if (!string.IsNullOrWhiteSpace(type))
        {
            var normalizedType = type.Trim();
            query = query.Where(row => row.notification.Type == normalizedType);
        }

        if (!string.IsNullOrWhiteSpace(channel))
        {
            var normalizedChannel = channel.Trim();
            query = query.Where(row => row.notification.Channel == normalizedChannel);
        }

        if (isRead.HasValue)
        {
            query = query.Where(row => row.notification.IsRead == isRead.Value);
        }

        if (start.HasValue)
        {
            query = query.Where(row => row.notification.CreatedAt >= start.Value);
        }

        if (endExclusive.HasValue)
        {
            query = query.Where(row => row.notification.CreatedAt < endExclusive.Value);
        }

        var totalCount = await query.CountAsync(cancellationToken);
        var items = await query
            .OrderByDescending(row => row.notification.CreatedAt)
            .Skip((Math.Max(page, 1) - 1) * Math.Clamp(pageSize, 1, 50))
            .Take(Math.Clamp(pageSize, 1, 50))
            .Select(row => new InAppNotificationLogListItemResponse
            {
                Id = row.notification.Id,
                UserId = row.notification.UserId,
                RecipientName = row.user.FullName,
                RecipientEmail = row.user.Email,
                Type = row.notification.Type,
                Title = row.notification.Title,
                Body = row.notification.Body,
                Channel = row.notification.Channel,
                IsRead = row.notification.IsRead,
                ReadAt = row.notification.ReadAt,
                SentAt = row.notification.SentAt,
                CreatedAt = row.notification.CreatedAt
            })
            .ToListAsync(cancellationToken);

        return new PagedResult<InAppNotificationLogListItemResponse>
        {
            Items = items,
            TotalCount = totalCount,
            Page = Math.Max(page, 1),
            PageSize = Math.Clamp(pageSize, 1, 50)
        };
    }
}
