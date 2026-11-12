using System.Text.Json;
using Microsoft.Extensions.DependencyInjection;
using MoveVN.Application.Common.Interfaces;
using MoveVN.Domain.Entities;
using MoveVN.Infrastructure.Persistence;

namespace MoveVN.Infrastructure.Services;

public class QueuedEmailSender : IEmailSender
{
    private readonly IServiceScopeFactory _scopeFactory;

    public QueuedEmailSender(IServiceScopeFactory scopeFactory)
    {
        _scopeFactory = scopeFactory;
    }

    public Task SendOtpAsync(
        string email,
        string otp,
        string purpose,
        CancellationToken cancellationToken = default)
        => EnqueueAsync(
            "Otp",
            email,
            null,
            $"MoveVN OTP - {OtpPurposeLabels.GetLabel(purpose)}",
            new OtpEmailPayload(otp, purpose),
            cancellationToken);

    public Task SendDepositRequestAsync(
        string email,
        string customerName,
        string bookingCode,
        string vehicleName,
        decimal depositAmount,
        CancellationToken cancellationToken = default)
        => EnqueueAsync(
            "DepositRequest",
            email,
            customerName,
            "Yêu cầu đặt cọc cho đơn thuê xe - MoveVN",
            new DepositEmailPayload(customerName, bookingCode, vehicleName, depositAmount),
            cancellationToken);

    public Task SendNotificationAsync(
        string email,
        string recipientName,
        string title,
        string body,
        CancellationToken cancellationToken = default,
        string? emailType = null)
    {
        var resolvedType = string.IsNullOrWhiteSpace(emailType) ? "Notification" : emailType.Trim();
        return EnqueueAsync(
            resolvedType,
            email,
            recipientName,
            $"MoveVN - {NormalizeSubject(title)}",
            new NotificationEmailPayload(recipientName, title, body),
            cancellationToken);
    }

    public Task SendBroadcastAsync(
        string email,
        string recipientName,
        string title,
        string body,
        long emailAccountId,
        CancellationToken cancellationToken = default)
        => EnqueueAsync(
            "Broadcast",
            email,
            recipientName,
            $"MoveVN - {NormalizeSubject(title)}",
            new NotificationEmailPayload(recipientName, title, body),
            cancellationToken,
            emailAccountId);

    private async Task EnqueueAsync<TPayload>(
        string emailType,
        string email,
        string? recipientName,
        string subject,
        TPayload payload,
        CancellationToken cancellationToken,
        long? emailAccountId = null)
    {
        using var scope = _scopeFactory.CreateScope();
        var dbContext = scope.ServiceProvider.GetRequiredService<AppDbContext>();
        var now = DateTime.UtcNow;
        dbContext.EmailLogs.Add(new EmailLog
        {
            EmailType = emailType,
            RecipientEmail = email.Trim(),
            RecipientName = recipientName?.Trim(),
            Subject = subject,
            PayloadJson = JsonSerializer.Serialize(payload),
            ContentPreview = BuildContentPreview(emailType, payload, scope.ServiceProvider.GetRequiredService<IEncryptionService>()),
            EmailAccountId = emailAccountId,
            Status = "Pending",
            AttemptCount = 0,
            MaxAttempts = 3,
            NextAttemptAt = now,
            CreatedAt = now,
            UpdatedAt = now
        });
        await dbContext.SaveChangesAsync(cancellationToken);
    }

    private static string NormalizeSubject(string title)
    {
        var subject = title.Replace("\r", " ").Replace("\n", " ").Trim();
        return subject.Length <= 120 ? subject : subject[..117] + "...";
    }

    private static string? BuildContentPreview(string emailType, object? payload, IEncryptionService encryption)
    {
        var preview = emailType switch
        {
            "Otp" when payload is OtpEmailPayload otp =>
                encryption.Encrypt($"Mã OTP: {otp.Otp}\nMục đích: {OtpPurposeLabels.GetLabel(otp.Purpose)}"),
            "Notification" when payload is NotificationEmailPayload notification =>
                $"{notification.Title}\n\n{notification.Body}",
            "BookingReminder" when payload is NotificationEmailPayload reminder =>
                $"{reminder.Title}\n\n{reminder.Body}",
            "Broadcast" when payload is NotificationEmailPayload broadcast =>
                $"{broadcast.Title}\n\n{broadcast.Body}",
            "DepositRequest" when payload is DepositEmailPayload deposit =>
                $"Yêu cầu đặt cọc cho booking {deposit.BookingCode} - xe {deposit.VehicleName}: {deposit.DepositAmount:N0}đ.",
            _ => null
        };

        if (string.IsNullOrWhiteSpace(preview))
        {
            return null;
        }

        var normalized = preview.Replace("\r\n", "\n").Trim();
        return normalized.Length <= 8000 ? normalized : normalized[..8000];
    }
}
