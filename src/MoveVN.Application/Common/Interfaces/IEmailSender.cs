namespace MoveVN.Application.Common.Interfaces;

public interface IEmailSender
{
    Task SendOtpAsync(string email, string otp, string purpose, CancellationToken cancellationToken = default);
    Task SendDepositRequestAsync(string email, string customerName, string bookingCode, string vehicleName, decimal depositAmount, CancellationToken cancellationToken = default);
    Task SendNotificationAsync(string email, string recipientName, string title, string body, CancellationToken cancellationToken = default, string? emailType = null);
    Task SendNotificationOnceAsync(long notificationId, string email, string recipientName, string title, string body,
        CancellationToken cancellationToken = default, string? emailType = null)
        => SendNotificationAsync(email, recipientName, title, body, cancellationToken, emailType);
    Task SendBroadcastAsync(string email, string recipientName, string title, string body, long emailAccountId, CancellationToken cancellationToken = default);
}
