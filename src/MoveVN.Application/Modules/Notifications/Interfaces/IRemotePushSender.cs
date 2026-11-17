using MoveVN.Domain.Entities;

namespace MoveVN.Application.Modules.Notifications.Interfaces;

// A successful ticket only means Expo accepted the message. The receipt is checked later.
public sealed record RemotePushResult(bool Success, string? ReceiptId = null, string? Error = null);

public interface IRemotePushSender
{
    Task<RemotePushResult> SendAsync(string token, Notification notification, CancellationToken ct);
    Task<RemotePushResult> GetReceiptAsync(string receiptId, CancellationToken ct);
}
