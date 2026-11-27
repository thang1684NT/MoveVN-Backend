using MoveVN.Application.Common;
using MoveVN.Application.Common.Errors;
using MoveVN.Application.Common.Exceptions;
using MoveVN.Application.Common.Interfaces;
using MoveVN.Application.Common.Models;
using MoveVN.Application.Interfaces;
using MoveVN.Application.Modules.Auth.Interfaces;
using MoveVN.Application.Modules.Notifications.DTOs;
using MoveVN.Application.Modules.Notifications.Interfaces;
using MoveVN.Application.Modules.SystemConfigs.DTOs;
using MoveVN.Application.Modules.SystemConfigs.Interfaces;
using MoveVN.Domain.Documents;
using MoveVN.Domain.Entities;

namespace MoveVN.Application.Modules.Notifications.Services;

public class NotificationService : INotificationService
{
    private const int MaxPageSize = 50;
    private static readonly HashSet<string> ValidTargetTypes = new(StringComparer.OrdinalIgnoreCase) { "All", "ByRole", "ByUser" };
    private static readonly HashSet<string> ValidRoles = new(StringComparer.OrdinalIgnoreCase) { "Customer", "Owner", "Staff", "Admin" };
    private readonly ICurrentUserContext _currentUserContext;
    private readonly IUserRepository _userRepository;
    private readonly INotificationRepository _notificationRepository;
    private readonly INotificationRealtimeDispatcher _realtimeDispatcher;
    private readonly IEmailSender _emailSender;
    private readonly ISystemConfigService _systemConfigService;
    private readonly IBroadcastNotificationLogService _broadcastLogService;
    private readonly IEmailAccountResolver _emailAccountResolver;

    public NotificationService(
        ICurrentUserContext currentUserContext,
        IUserRepository userRepository,
        INotificationRepository notificationRepository,
        INotificationRealtimeDispatcher realtimeDispatcher,
        IEmailSender emailSender,
        ISystemConfigService systemConfigService,
        IBroadcastNotificationLogService broadcastLogService,
        IEmailAccountResolver emailAccountResolver)
    {
        _currentUserContext = currentUserContext;
        _userRepository = userRepository;
        _notificationRepository = notificationRepository;
        _realtimeDispatcher = realtimeDispatcher;
        _emailSender = emailSender;
        _systemConfigService = systemConfigService;
        _broadcastLogService = broadcastLogService;
        _emailAccountResolver = emailAccountResolver;
    }

    public async Task<PagedResult<NotificationResponse>> GetMineAsync(bool? unreadOnly, int page, int pageSize, CancellationToken cancellationToken = default, string? lang = null, string? category = null)
    {
        var userId = GetCurrentUserId();
        category = string.IsNullOrWhiteSpace(category) ? null : category.Trim().ToLowerInvariant();
        if (category is not null && !NotificationCategories.Values.Contains(category))
            throw new AppException(ErrorCode.VALIDATION_ERROR, ["Invalid notification category."]);
        pageSize = Math.Clamp(pageSize, 1, MaxPageSize);
        page = Math.Clamp(page, 1, int.MaxValue / pageSize);
        var result = await _notificationRepository.GetMineAsync(userId, unreadOnly == true, page, pageSize, cancellationToken, category);

        return new PagedResult<NotificationResponse>
        {
            Items = result.Items.Select(x => Map(x, lang)).ToList(),
            TotalCount = result.TotalCount,
            Page = page,
            PageSize = pageSize
        };
    }

    public async Task<NotificationUnreadCountResponse> GetUnreadCountAsync(CancellationToken cancellationToken = default)
    {
        var userId = GetCurrentUserId();
        return new NotificationUnreadCountResponse
        {
            UnreadCount = await GetUnreadCountAsync(userId, cancellationToken)
        };
    }

    public async Task<NotificationResponse> MarkAsReadAsync(long id, CancellationToken cancellationToken = default, string? lang = null)
    {
        var userId = GetCurrentUserId();
        var notification = await _notificationRepository.GetByUserAsync(id, userId, cancellationToken)
            ?? throw new AppException(ErrorCode.NOTIFICATION_NOT_FOUND);

        if (!notification.IsRead)
        {
            notification.IsRead = true;
            notification.ReadAt = DateTime.UtcNow;
            await _notificationRepository.SaveChangesAsync(cancellationToken);
            await _realtimeDispatcher.SendUnreadCountAsync(userId, await GetUnreadCountAsync(userId, cancellationToken), cancellationToken);
        }

        return Map(notification, lang);
    }

    public async Task<MarkAllNotificationsReadResponse> MarkAllAsReadAsync(CancellationToken cancellationToken = default)
    {
        var userId = GetCurrentUserId();
        var updatedCount = await _notificationRepository.MarkAllReadAsync(userId, DateTime.UtcNow, cancellationToken);
        if (updatedCount > 0)
        {
            await _realtimeDispatcher.SendUnreadCountAsync(userId, await GetUnreadCountAsync(userId, cancellationToken), cancellationToken);
        }

        return new MarkAllNotificationsReadResponse { UpdatedCount = updatedCount };
    }

    public async Task<NotificationResponse> CreateAsync(CreateNotificationRequest request, CancellationToken cancellationToken = default)
    {
        var user = await _userRepository.GetByIdAsync(request.UserId, cancellationToken)
            ?? throw new AppException(ErrorCode.USER_NOT_FOUND);

        var channel = NormalizeChannel(request.Channel);
        var sendsInApp = channel is "InApp" or "Both";
        var sendsEmail = channel is "Email" or "Both";
        var deduplicationKey = string.IsNullOrWhiteSpace(request.DeduplicationKey)
            ? null
            : request.DeduplicationKey.Trim();

        if (deduplicationKey is not null)
        {
            var existing = await _notificationRepository.GetByDeduplicationKeyAsync(user.Id, deduplicationKey, cancellationToken);
            if (existing is not null)
            {
                return Map(existing);
            }
        }

        var now = DateTime.UtcNow;
        var notification = new Notification
        {
            UserId = user.Id,
            Type = request.Type.Trim(),
            Title = request.Title.Trim(),
            Body = request.Body.Trim(),
            DataJson = string.IsNullOrWhiteSpace(request.DataJson) ? null : request.DataJson.Trim(),
            Channel = channel,
            DeduplicationKey = deduplicationKey,
            IsRead = !sendsInApp,
            ReadAt = sendsInApp ? null : now,
            SentAt = now,
            CreatedAt = now
        };

        var persisted = await _notificationRepository.AddOrGetAsync(notification, cancellationToken);
        if (!ReferenceEquals(persisted, notification)) return Map(persisted);

        var response = Map(notification);
        if (sendsInApp)
        {
            await _realtimeDispatcher.SendCreatedAsync(user.Id, response, await GetUnreadCountAsync(user.Id, cancellationToken), cancellationToken);
        }

        if (sendsEmail)
        {
            await SendEmailNotificationIfAllowedAsync(user, notification, cancellationToken);
        }

        return response;
    }

    public async Task<BroadcastNotificationResponse> BroadcastAsync(BroadcastNotificationRequest request, CancellationToken cancellationToken = default)
    {
        var title = request.Title.Trim();
        var body = request.Body.Trim();
        if (string.IsNullOrWhiteSpace(title) || string.IsNullOrWhiteSpace(body))
        {
            throw new AppException(ErrorCode.VALIDATION_ERROR, ["Tiêu đề và nội dung thông báo không được để trống."]);
        }

        var channel = NormalizeChannel(request.Channel);
        var targetType = ValidTargetTypes.FirstOrDefault(value =>
            string.Equals(value, request.TargetType, StringComparison.OrdinalIgnoreCase)) ?? "All";
        var targetRoles = request.TargetRoles ?? [];
        var targetUserIds = request.TargetUserIds ?? [];
        var sendInApp = channel is "InApp" or "Both";
        var sendEmail = channel is "Email" or "Both";

        EmailAccount? broadcastEmailAccount = null;
        if (sendEmail)
        {
            if (request.EmailAccountId is not long emailAccountId)
            {
                throw new AppException(ErrorCode.VALIDATION_ERROR, ["Vui lòng chọn tài khoản email gửi."]);
            }

            broadcastEmailAccount = await _emailAccountResolver.GetByIdAsync(emailAccountId, cancellationToken)
                ?? throw new AppException(ErrorCode.EMAIL_ACCOUNT_NOT_FOUND);
            if (!broadcastEmailAccount.IsActive)
            {
                throw new AppException(ErrorCode.EMAIL_ACCOUNT_INACTIVE);
            }

            if (!EmailAccountQuota.HasAvailable(broadcastEmailAccount, DateTime.UtcNow))
            {
                throw new AppException(ErrorCode.EMAIL_ACCOUNT_QUOTA_EXCEEDED);
            }
        }

        var currentUserId = _currentUserContext.UserId ?? 0;
        var senderUser = await _userRepository.GetByIdAsync(currentUserId, cancellationToken);
        var senderRole = "Unknown";
        if (senderUser != null)
        {
            var admins = await _userRepository.GetUsersByRoleAsync(["Admin"], cancellationToken);
            senderRole = admins.Any(user => user.Id == currentUserId) ? "Admin" : "Staff";
        }

        // Log the broadcast to MongoDB
        var log = new BroadcastNotificationLogDocument
        {
            SenderId = currentUserId,
            SenderName = senderUser?.FullName ?? "Unknown",
            SenderRole = senderRole,
            Title = request.Title,
            Body = request.Body,
            Channel = request.Channel,
            EmailAccountId = broadcastEmailAccount?.Id,
            EmailAccountCode = broadcastEmailAccount?.Code,
            FromEmail = broadcastEmailAccount?.FromEmail,
            TargetType = request.TargetType,
            TargetRoles = targetRoles.ToList(),
            TargetUserIds = targetUserIds.ToList(),
            IpAddress = null, // Can inject IHttpContextAccessor if needed
            Timestamp = DateTime.UtcNow
        };
        List<User> targetUsers = targetType switch
        {
            "ByRole" when targetRoles.Count > 0 =>
                await _userRepository.GetUsersByRoleAsync(
                    targetRoles.Where(r => ValidRoles.Contains(r)),
                    cancellationToken),
            "ByUser" when targetUserIds.Count > 0 =>
                await _userRepository.GetUsersByIdsAsync(targetUserIds, cancellationToken),
            _ => await _userRepository.GetAllActiveUsersAsync(cancellationToken)
        };

        var result = new BroadcastNotificationResponse { TotalTargeted = targetUsers.Count };
        var now = DateTime.UtcNow;

        var emailTargets = new List<(string Email, string FullName, long UserId)>();

        foreach (var user in targetUsers)
        {
            try
            {
                if (sendInApp)
                {
                    var notification = new Notification
                    {
                        UserId = user.Id,
                        Type = "Broadcast",
                        Title = title,
                        Body = body,
                        Channel = "InApp",
                        IsRead = false,
                        SentAt = now,
                        CreatedAt = now
                    };
                    await _notificationRepository.AddOrGetAsync(notification, cancellationToken);
                    var unread = await GetUnreadCountAsync(user.Id, cancellationToken);
                    await _realtimeDispatcher.SendCreatedAsync(user.Id, Map(notification), unread, cancellationToken);
                }

                if (sendEmail && !string.IsNullOrWhiteSpace(user.Email))
                {
                    var preference = await _notificationRepository.GetPreferenceByUserIdAsync(user.Id, cancellationToken);
                    if (preference is not { EmailEnabled: false })
                    {
                        emailTargets.Add((user.Email, user.FullName, user.Id));
                    }
                }

                result.SuccessCount++;
            }
            catch (Exception ex)
            {
                result.FailedCount++;
                result.Errors.Add($"UserId={user.Id}: {ex.Message}");
            }
        }

        if (emailTargets.Count > 0)
        {
            foreach (var target in emailTargets)
            {
                try
                {
                    await _emailSender.SendBroadcastAsync(
                        target.Email,
                        target.FullName,
                        title,
                        body,
                        broadcastEmailAccount!.Id,
                        cancellationToken);
                    result.EmailQueuedCount++;
                }
                catch (Exception exception)
                {
                    result.Errors.Add($"UserId={target.UserId}: email enqueue failed: {exception.Message}");
                    result.FailedCount++;
                    result.SuccessCount = Math.Max(0, result.SuccessCount - 1);
                }
            }
        }

        log.TotalTargeted = result.TotalTargeted;
        log.SuccessCount = result.SuccessCount;
        log.FailedCount = result.FailedCount;
        log.Errors = result.Errors.Take(100).ToList();
        log.Status = result.FailedCount == 0
            ? "Completed"
            : result.SuccessCount == 0 ? "Failed" : "Partial";
        log.CompletedAt = DateTime.UtcNow;
        await _broadcastLogService.LogBroadcastAsync(log, cancellationToken);

        return result;
    }

    private long GetCurrentUserId()
    {
        return _currentUserContext.UserId
            ?? throw new AppException(ErrorCode.UNAUTHORIZED);
    }

    private Task<int> GetUnreadCountAsync(long userId, CancellationToken cancellationToken)
        => _notificationRepository.GetUnreadCountAsync(userId, cancellationToken);

    private static string NormalizeChannel(string? channel)
        => channel?.Trim() switch
        {
            "Email" => "Email",
            "Both" => "Both",
            _ => "InApp"
        };

    private async Task SendEmailNotificationIfAllowedAsync(User user, Notification notification, CancellationToken cancellationToken)
    {
        if (!await _systemConfigService.GetBoolAsync(SystemConfigKeys.NotificationEmailEnabled, true, cancellationToken))
        {
            return;
        }

        if (string.IsNullOrWhiteSpace(user.Email))
        {
            return;
        }

        var preference = await _notificationRepository.GetPreferenceByUserIdAsync(user.Id, cancellationToken);
        if (preference is { EmailEnabled: false })
        {
            return;
        }

        await _emailSender.SendNotificationAsync(
            user.Email,
            user.FullName,
            notification.Title,
            notification.Body,
            cancellationToken,
            notification.Type == "BookingReminder" ? "BookingReminder" : null);
    }

    private static NotificationResponse Map(Notification notification, string? lang = null)
    {
        var text = NotificationVietnameseText.Present(notification.Type, notification.Title, notification.Body, lang);
        return new()
        {
            Id = notification.Id,
            Type = notification.Type,
            Category = NotificationCategories.Resolve(notification),
            Title = text.Title,
            Body = text.Body,
            DataJson = notification.DataJson,
            Channel = notification.Channel,
            IsRead = notification.IsRead,
            ReadAt = notification.ReadAt,
            SentAt = notification.SentAt,
            CreatedAt = notification.CreatedAt
        };
    }
}
