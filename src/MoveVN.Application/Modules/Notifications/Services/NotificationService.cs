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
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Logging.Abstractions;

namespace MoveVN.Application.Modules.Notifications.Services;

public class NotificationService : INotificationService, INotificationEmailRecovery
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
    private readonly ILogger<NotificationService> _logger;

    public NotificationService(
        ICurrentUserContext currentUserContext,
        IUserRepository userRepository,
        INotificationRepository notificationRepository,
        INotificationRealtimeDispatcher realtimeDispatcher,
        IEmailSender emailSender,
        ISystemConfigService systemConfigService,
        IBroadcastNotificationLogService broadcastLogService,
        IEmailAccountResolver emailAccountResolver,
        ILogger<NotificationService>? logger = null)
    {
        _currentUserContext = currentUserContext;
        _userRepository = userRepository;
        _notificationRepository = notificationRepository;
        _realtimeDispatcher = realtimeDispatcher;
        _emailSender = emailSender;
        _systemConfigService = systemConfigService;
        _broadcastLogService = broadcastLogService;
        _emailAccountResolver = emailAccountResolver;
        _logger = logger ?? NullLogger<NotificationService>.Instance;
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
                // Pending email is recovered by the worker after the notification transaction commits.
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
            EmailQueuePending = sendsEmail,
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
            await TryPublishCreatedAsync(user.Id, response, cancellationToken);
        }

        return response;
    }

    public async Task<BroadcastNotificationResponse> BroadcastAsync(BroadcastNotificationRequest request, CancellationToken cancellationToken = default)
    {
        var title = request.Title?.Trim() ?? "";
        var body = request.Body?.Trim() ?? "";
        if (title.Length is < 1 or > 200 || body.Length is < 1 or > 2000)
        {
            throw new AppException(ErrorCode.VALIDATION_ERROR, ["Tiêu đề phải có 1–200 ký tự; nội dung phải có 1–2.000 ký tự."]);
        }

        if (request.Channel is not ("InApp" or "Email" or "Both"))
            throw new AppException(ErrorCode.VALIDATION_ERROR, ["Kênh thông báo không hợp lệ."]);
        var channel = request.Channel;
        var targetType = ValidTargetTypes.FirstOrDefault(value =>
            string.Equals(value, request.TargetType?.Trim(), StringComparison.OrdinalIgnoreCase));
        var suppliedRoles = request.TargetRoles ?? [];
        var targetRoles = suppliedRoles.Select(role => ValidRoles.FirstOrDefault(valid =>
            string.Equals(valid, role?.Trim(), StringComparison.OrdinalIgnoreCase))).ToList();
        var targetUserIds = (request.TargetUserIds ?? []).Distinct().ToList();
        if (targetType is null || targetType == "ByRole" && (targetRoles.Count == 0 || targetRoles.Any(role => role is null))
            || targetType == "ByUser" && (targetUserIds.Count == 0 || targetUserIds.Any(id => id <= 0)))
            throw new AppException(ErrorCode.VALIDATION_ERROR, ["Vui lòng chọn đúng nhóm hoặc người nhận thông báo."]);
        var selectedRoles = targetRoles.OfType<string>().Distinct(StringComparer.OrdinalIgnoreCase).ToList();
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
            Title = title,
            Body = body,
            Channel = channel,
            EmailAccountId = broadcastEmailAccount?.Id,
            EmailAccountCode = broadcastEmailAccount?.Code,
            FromEmail = broadcastEmailAccount?.FromEmail,
            TargetType = targetType,
            TargetRoles = selectedRoles,
            TargetUserIds = targetUserIds.ToList(),
            IpAddress = null, // Can inject IHttpContextAccessor if needed
            Timestamp = DateTime.UtcNow
        };
        List<User> targetUsers = targetType switch
        {
            "ByRole" =>
                await _userRepository.GetUsersByRoleAsync(
                    selectedRoles,
                    cancellationToken),
            "ByUser" =>
                await _userRepository.GetUsersByIdsAsync(targetUserIds, cancellationToken),
            _ => await _userRepository.GetAllActiveUsersAsync(cancellationToken)
        };
        targetUsers = targetUsers.Where(user => user.Status == "Active").DistinctBy(user => user.Id).ToList();

        var result = new BroadcastNotificationResponse { TotalTargeted = targetUsers.Count };
        var now = DateTime.UtcNow;

        foreach (var user in targetUsers)
        {
            cancellationToken.ThrowIfCancellationRequested();
            var failuresBefore = result.Errors.Count;
            var acceptedBefore = result.InAppCreatedCount + result.EmailQueuedCount;
            if (sendInApp)
            {
                try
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
                    result.InAppCreatedCount++;
                    await TryPublishCreatedAsync(user.Id, Map(notification), cancellationToken);
                }
                catch (Exception ex) when (!cancellationToken.IsCancellationRequested)
                {
                    result.Errors.Add($"UserId={user.Id}: in-app: {ex.Message}");
                }
            }

            if (sendEmail)
            {
                try
                {
                    var preference = string.IsNullOrWhiteSpace(user.Email)
                        ? null : await _notificationRepository.GetPreferenceByUserIdAsync(user.Id, cancellationToken);
                    if (string.IsNullOrWhiteSpace(user.Email) || preference is { EmailEnabled: false })
                        result.EmailSkippedCount++;
                    else
                    {
                        await _emailSender.SendBroadcastAsync(user.Email, user.FullName, title, body,
                            broadcastEmailAccount!.Id, cancellationToken);
                        result.EmailQueuedCount++;
                    }
                }
                catch (Exception ex) when (!cancellationToken.IsCancellationRequested)
                {
                    result.Errors.Add($"UserId={user.Id}: email enqueue: {ex.Message}");
                }
            }

            if (result.Errors.Count > failuresBefore) result.FailedCount++;
            else if (result.InAppCreatedCount + result.EmailQueuedCount > acceptedBefore) result.SuccessCount++;
            else result.SkippedCount++;
        }

        log.TotalTargeted = result.TotalTargeted;
        log.SuccessCount = result.SuccessCount;
        log.FailedCount = result.FailedCount;
        log.SkippedCount = result.SkippedCount;
        log.InAppCreatedCount = result.InAppCreatedCount;
        log.EmailSkippedCount = result.EmailSkippedCount;
        log.EmailQueuedCount = result.EmailQueuedCount;
        log.Errors = result.Errors.Take(100).ToList();
        log.Status = result.FailedCount == 0
            ? "Completed"
            : result.InAppCreatedCount + result.EmailQueuedCount == 0 ? "Failed" : "Partial";
        log.CompletedAt = DateTime.UtcNow;
        await _broadcastLogService.LogBroadcastAsync(log, cancellationToken);

        return result;
    }

    private long GetCurrentUserId()
    {
        return _currentUserContext.UserId
            ?? throw new AppException(ErrorCode.UNAUTHORIZED);
    }

    private async Task TryPublishCreatedAsync(long userId, NotificationResponse response, CancellationToken ct)
    {
        try { await _realtimeDispatcher.SendCreatedAsync(userId, response, await GetUnreadCountAsync(userId, ct), ct); }
        catch (Exception error)
        {
            // The inbox is durable. A transient realtime failure must not block another delivery channel.
            _logger.LogWarning(error, "Realtime notification {NotificationId} could not be published", response.Id);
        }
    }

    private Task SendEmailIfRequiredAsync(User user, Notification notification, CancellationToken ct)
        => notification.Channel is "Email" or "Both"
            ? SendEmailNotificationIfAllowedAsync(user, notification, ct) : Task.CompletedTask;

    public async Task EnsureEmailQueuedAsync(long userId, long notificationId, CancellationToken cancellationToken = default)
    {
        var user = await _userRepository.GetByIdAsync(userId, cancellationToken);
        var notification = await _notificationRepository.GetByUserAsync(notificationId, userId, cancellationToken);
        if (user is not null && notification is { EmailQueuePending: true })
            await SendEmailIfRequiredAsync(user, notification, cancellationToken);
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

        await _emailSender.SendNotificationOnceAsync(
            notification.Id,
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
