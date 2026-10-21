using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using Microsoft.EntityFrameworkCore;
using MoveVN.Application.Common.Interfaces;
using MoveVN.Application.Common.Models;
using MoveVN.Application.Modules.Notifications.DTOs;
using MoveVN.Application.Modules.UserSecurity.Interfaces;
using MoveVN.Infrastructure.Persistence;

namespace MoveVN.Api.Controllers.Admin;

[Authorize(Roles = "Admin")]
[ApiController]
[Route("api/admin/notification-logs")]
public class NotificationLogsController : BaseApiController
{
    private readonly AppDbContext _context;
    private readonly IPinService _pinService;
    private readonly IEncryptionService _encryption;

    public NotificationLogsController(AppDbContext context, IPinService pinService, IEncryptionService encryption)
    {
        _context = context;
        _pinService = pinService;
        _encryption = encryption;
    }

    [HttpGet("emails")]
    public async Task<ActionResult<ApiResponse<PagedResult<EmailLogListItemResponse>>>> GetEmails(
        [FromQuery] string? keyword,
        [FromQuery] string? status,
        [FromQuery] string? emailType,
        [FromQuery] DateTime? fromDate,
        [FromQuery] DateTime? toDate,
        [FromQuery] int page = 1,
        [FromQuery] int pageSize = 10,
        CancellationToken cancellationToken = default)
    {
        var start = StartOfDayUtc(fromDate);
        var endExclusive = EndExclusiveUtc(toDate);
        if (start.HasValue && endExclusive.HasValue && start >= endExclusive)
        {
            return BadRequest(ApiResponse<object>.Failed(
                "NOTIFICATION_LOG_DATE_RANGE_INVALID",
                "fromDate must be earlier than or equal to toDate."));
        }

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
                CreatedAt = log.CreatedAt,
                SentAt = log.SentAt
            })
            .ToListAsync(cancellationToken);

        return Success(new PagedResult<EmailLogListItemResponse>
        {
            Items = items,
            TotalCount = totalCount,
            Page = Math.Max(page, 1),
            PageSize = Math.Clamp(pageSize, 1, 50)
        });
    }

    [HttpGet("emails/{id:long}")]
    public async Task<ActionResult<ApiResponse<EmailLogDetailResponse>>> GetEmailDetail(
        long id,
        CancellationToken cancellationToken = default)
    {
        var item = await _context.EmailLogs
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
                CreatedAt = log.CreatedAt,
                SentAt = log.SentAt,
                ContentPreview = null,
                UpdatedAt = log.UpdatedAt,
                NextAttemptAt = log.NextAttemptAt,
                ProcessingStartedAt = log.ProcessingStartedAt
            })
            .FirstOrDefaultAsync(cancellationToken);

        if (item == null)
        {
            return NotFound(ApiResponse<EmailLogDetailResponse>.Failed(
                "NOTIFICATION_LOG_EMAIL_NOT_FOUND",
                "Email log was not found."));
        }

        return Success(item);
    }

    [HttpPost("emails/{id:long}/content")]
    public async Task<ActionResult<ApiResponse<EmailLogDetailResponse>>> RevealEmailContent(
        long id,
        [FromBody] RevealEmailContentRequest request,
        CancellationToken cancellationToken = default)
    {
        await _pinService.VerifyCurrentUserPinAsync(request.PinCode, cancellationToken);

        var item = await _context.EmailLogs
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
                CreatedAt = log.CreatedAt,
                SentAt = log.SentAt,
                ContentPreview = log.ContentPreview,
                UpdatedAt = log.UpdatedAt,
                NextAttemptAt = log.NextAttemptAt,
                ProcessingStartedAt = log.ProcessingStartedAt
            })
            .FirstOrDefaultAsync(cancellationToken);

        if (item == null)
        {
            return NotFound(ApiResponse<EmailLogDetailResponse>.Failed(
                "NOTIFICATION_LOG_EMAIL_NOT_FOUND",
                "Email log was not found."));
        }

        if (item.EmailType == "Otp" && !string.IsNullOrWhiteSpace(item.ContentPreview))
        {
            item.ContentPreview = _encryption.Decrypt(item.ContentPreview);
        }

        return Success(item);
    }

    [HttpGet("in-app")]
    public async Task<ActionResult<ApiResponse<PagedResult<InAppNotificationLogListItemResponse>>>> GetInAppNotifications(
        [FromQuery] string? keyword,
        [FromQuery] string? type,
        [FromQuery] string? channel,
        [FromQuery] bool? isRead,
        [FromQuery] DateTime? fromDate,
        [FromQuery] DateTime? toDate,
        [FromQuery] int page = 1,
        [FromQuery] int pageSize = 10,
        CancellationToken cancellationToken = default)
    {
        var start = StartOfDayUtc(fromDate);
        var endExclusive = EndExclusiveUtc(toDate);
        if (start.HasValue && endExclusive.HasValue && start >= endExclusive)
        {
            return BadRequest(ApiResponse<object>.Failed(
                "NOTIFICATION_LOG_DATE_RANGE_INVALID",
                "fromDate must be earlier than or equal to toDate."));
        }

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

        return Success(new PagedResult<InAppNotificationLogListItemResponse>
        {
            Items = items,
            TotalCount = totalCount,
            Page = Math.Max(page, 1),
            PageSize = Math.Clamp(pageSize, 1, 50)
        });
    }

    private static DateTime? StartOfDayUtc(DateTime? value)
        => value.HasValue
            ? DateTime.SpecifyKind(value.Value.Date, DateTimeKind.Utc)
            : null;

    private static DateTime? EndExclusiveUtc(DateTime? value)
        => value.HasValue
            ? DateTime.SpecifyKind(value.Value.Date.AddDays(1), DateTimeKind.Utc)
            : null;
}
