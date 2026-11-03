using MoveVN.Application.Common.Interfaces;
using MoveVN.Application.Common.Models;
using MoveVN.Application.Modules.Notifications.DTOs;
using MoveVN.Application.Modules.Notifications.Interfaces;
using MoveVN.Application.Modules.UserSecurity.Interfaces;

namespace MoveVN.Application.Modules.Notifications.Services;

public sealed class NotificationLogService(INotificationLogRepository repository, IPinService pinService, IEncryptionService encryption) : INotificationLogService
{
    private static (DateTime? Start, DateTime? End) Range(DateTime? from, DateTime? to)
    {
        if (from.HasValue && to.HasValue && from.Value.Date > to.Value.Date || to?.Date == DateTime.MaxValue.Date)
            throw new NotificationLogDateException();
        return (from.HasValue ? DateTime.SpecifyKind(from.Value.Date, DateTimeKind.Utc) : null,
            to.HasValue ? DateTime.SpecifyKind(to.Value.Date.AddDays(1), DateTimeKind.Utc) : null);
    }

    public Task<PagedResult<EmailLogListItemResponse>> GetEmailsAsync(string? keyword, string? status, string? emailType, DateTime? fromDate, DateTime? toDate, int page, int pageSize, CancellationToken ct)
    {
        var (start, end) = Range(fromDate, toDate);
        return repository.GetEmailsAsync(keyword, status, emailType, start, end, page, pageSize, ct);
    }

    public Task<EmailLogDetailResponse?> GetEmailAsync(long id, CancellationToken ct) => repository.GetEmailAsync(id, false, ct);

    public async Task<EmailLogDetailResponse?> RevealEmailAsync(long id, string pin, CancellationToken ct)
    {
        await pinService.VerifyCurrentUserPinAsync(pin, ct);
        var item = await repository.GetEmailAsync(id, true, ct);
        if (item?.EmailType == "Otp" && !string.IsNullOrWhiteSpace(item.ContentPreview))
            item.ContentPreview = encryption.Decrypt(item.ContentPreview);
        return item;
    }

    public Task<PagedResult<InAppNotificationLogListItemResponse>> GetInAppAsync(string? keyword, string? type, string? channel, bool? isRead, DateTime? fromDate, DateTime? toDate, int page, int pageSize, CancellationToken ct)
    {
        var (start, end) = Range(fromDate, toDate);
        return repository.GetInAppAsync(keyword, type, channel, isRead, start, end, page, pageSize, ct);
    }
}
