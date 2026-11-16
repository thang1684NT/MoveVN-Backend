using System.Net;
using System.Net.Mail;
using System.Text.RegularExpressions;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.Logging;
using MoveVN.Application.Common.Errors;
using MoveVN.Application.Common.Exceptions;
using MoveVN.Application.Common.Interfaces;
using MoveVN.Domain.Entities;
using MoveVN.Infrastructure.Persistence;
using System.Text.Json;

namespace MoveVN.Infrastructure.Services;

public class SmtpEmailSender : IEmailSender
{
    private static readonly TimeSpan SendTimeout = TimeSpan.FromSeconds(20);
    private readonly IEncryptionService _encryption;
    private readonly IConfiguration _configuration;
    private readonly ILogger<SmtpEmailSender> _logger;
    private readonly AppDbContext _context;

    public SmtpEmailSender(
        IEncryptionService encryption,
        IConfiguration configuration,
        ILogger<SmtpEmailSender> logger,
        AppDbContext context)
    {
        _encryption = encryption;
        _configuration = configuration;
        _logger = logger;
        _context = context;
    }

    public async Task DeliverQueuedAsync(EmailLog emailLog, EmailAccount? account = null, CancellationToken cancellationToken = default)
    {
        if (string.IsNullOrWhiteSpace(emailLog.PayloadJson))
        {
            throw new InvalidOperationException($"Email log {emailLog.Id} has no delivery payload.");
        }

        switch (emailLog.EmailType)
        {
            case "Otp":
                var otp = JsonSerializer.Deserialize<OtpEmailPayload>(emailLog.PayloadJson)
                    ?? throw new InvalidOperationException($"Email log {emailLog.Id} has an invalid OTP payload.");
                await SendOtpAsync(emailLog.RecipientEmail, otp.Otp, otp.Purpose, account, cancellationToken);
                break;
            case "DepositRequest":
                var deposit = JsonSerializer.Deserialize<DepositEmailPayload>(emailLog.PayloadJson)
                    ?? throw new InvalidOperationException($"Email log {emailLog.Id} has an invalid deposit payload.");
                await SendDepositRequestAsync(
                    emailLog.RecipientEmail,
                    deposit.CustomerName,
                    deposit.BookingCode,
                    deposit.VehicleName,
                    deposit.DepositAmount,
                    account,
                    cancellationToken);
                break;
            case "Notification":
            case "BookingReminder":
            case "Broadcast":
                var notification = JsonSerializer.Deserialize<NotificationEmailPayload>(emailLog.PayloadJson)
                    ?? throw new InvalidOperationException($"Email log {emailLog.Id} has an invalid notification payload.");
                await SendNotificationAsync(
                    emailLog.RecipientEmail,
                    notification.RecipientName,
                    notification.Title,
                    notification.Body,
                    account,
                    cancellationToken);
                break;
            default:
                throw new InvalidOperationException($"Unsupported email type '{emailLog.EmailType}'.");
        }
    }

    public Task SendDepositRequestAsync(string email, string customerName, string bookingCode, string vehicleName, decimal depositAmount, CancellationToken cancellationToken = default)
        => SendDepositRequestAsync(email, customerName, bookingCode, vehicleName, depositAmount, null, cancellationToken);

    private async Task SendDepositRequestAsync(string email, string customerName, string bookingCode, string vehicleName, decimal depositAmount, EmailAccount? account, CancellationToken cancellationToken)
    {
        var settings = ResolveSettings(account);
        var subject = "Yêu cầu đặt cọc cho đơn thuê xe - MoveVN";
        var body = BuildDepositEmailBody(customerName, bookingCode, vehicleName, depositAmount);
        await SendAsync(settings, email, subject, body, cancellationToken);
    }

    public Task SendNotificationAsync(string email, string recipientName, string title, string body, CancellationToken cancellationToken = default, string? emailType = null)
        => SendNotificationAsync(email, recipientName, title, body, null, cancellationToken);

    private async Task SendNotificationAsync(string email, string recipientName, string title, string body, EmailAccount? account, CancellationToken cancellationToken)
    {
        if (bool.TryParse(_configuration["NOTIFICATION_EMAIL_ENABLED"], out var enabled) && !enabled)
        {
            _logger.LogInformation("Notification email is disabled. Skipped email to {Email}", email);
            throw new EmailDeliverySkippedException("Notification email is disabled.");
        }

        var settings = ResolveSettings(account);
        var subject = BuildNotificationSubject(title);
        var htmlBody = BuildNotificationEmailBody(recipientName, title, body);
        await SendAsync(settings, email, subject, htmlBody, cancellationToken);
    }

    public async Task SendBroadcastAsync(string email, string recipientName, string title, string body, long emailAccountId, CancellationToken cancellationToken = default)
    {
        var account = await _context.EmailAccounts
            .AsNoTracking()
            .FirstOrDefaultAsync(item => item.Id == emailAccountId, cancellationToken);
        await SendNotificationAsync(email, recipientName, title, body, account, cancellationToken);
    }

    public Task SendOtpAsync(string email, string otp, string purpose, CancellationToken cancellationToken = default)
        => SendOtpAsync(email, otp, purpose, null, cancellationToken);

    private async Task SendOtpAsync(string email, string otp, string purpose, EmailAccount? account, CancellationToken cancellationToken)
    {
        var settings = ResolveSettings(account, otpFallback: true);
        var subject = $"MoveVN OTP - {OtpPurposeLabels.GetLabel(purpose)}";
        var body = BuildOtpEmailBody(otp, purpose);
        await SendAsync(settings, email, subject, body, cancellationToken);
    }

    public async Task SendTestAsync(EmailAccount account, string toEmail, CancellationToken cancellationToken = default)
    {
        var settings = ResolveSettings(account);
        var body = $$"""
        <div style="font-family:Arial,sans-serif;line-height:1.6;color:#111827;max-width:600px;margin:0 auto">
            <h2 style="color:#4c1d95">MoveVN - Email test</h2>
            <p>Tài khoản <strong>{{WebUtility.HtmlEncode(account.DisplayName)}}</strong> đã gửi thử thành công.</p>
            <p>Email gửi: <strong>{{WebUtility.HtmlEncode(account.FromEmail)}}</strong></p>
            <p style="color:#6b7280;font-size:12px">Đây là email kiểm tra cấu hình SMTP.</p>
        </div>
        """;
        await SendAsync(settings, toEmail, "MoveVN - Email test", body, cancellationToken);
    }

    private SmtpSettings ResolveSettings(EmailAccount? account, bool otpFallback = false)
    {
        if (account is not null)
        {
            if (string.IsNullOrWhiteSpace(account.SmtpHost) || string.IsNullOrWhiteSpace(account.FromEmail))
            {
                throw new EmailDeliverySkippedException("Email account is missing SMTP host or from email.");
            }

            var password = string.IsNullOrWhiteSpace(account.SmtpPasswordEncrypted)
                ? null
                : _encryption.Decrypt(account.SmtpPasswordEncrypted);

            return new SmtpSettings(
                account.SmtpHost,
                account.SmtpPort,
                account.FromEmail,
                account.FromName,
                account.ReplyToEmail,
                account.EnableSsl,
                account.SmtpUsername,
                password);
        }

        var host = _configuration["SMTP_HOST"];
        var fromEmail = _configuration["SMTP_FROM_EMAIL"];
        if (string.IsNullOrWhiteSpace(host) || string.IsNullOrWhiteSpace(fromEmail))
        {
            if (otpFallback)
            {
                _logger.LogWarning("==================================================");
                _logger.LogWarning("SMTP HOST NOT CONFIG. OTP email skipped (code redacted for security).");
                _logger.LogWarning("==================================================");
                throw new EmailDeliverySkippedException("SMTP is not configured; OTP was not written to the application log.");
            }

            _logger.LogWarning("SMTP is not configured. Skipped email delivery.");
            throw new EmailDeliverySkippedException("SMTP is not configured.");
        }

        var port = int.TryParse(_configuration["SMTP_PORT"], out var parsedPort) ? parsedPort : 587;
        var enableSsl = !bool.TryParse(_configuration["SMTP_ENABLE_SSL"], out var parsedSsl) || parsedSsl;

        return new SmtpSettings(
            host,
            port,
            fromEmail,
            _configuration["SMTP_FROM_NAME"] ?? "MoveVN",
            null,
            enableSsl,
            _configuration["SMTP_USERNAME"],
            _configuration["SMTP_PASSWORD"]);
    }

    private async Task SendAsync(SmtpSettings settings, string email, string subject, string body, CancellationToken cancellationToken)
    {
        using var message = new MailMessage
        {
            From = new MailAddress(settings.FromEmail, settings.FromName),
            Subject = subject,
            Body = body,
            IsBodyHtml = true
        };
        message.To.Add(email);
        if (!string.IsNullOrWhiteSpace(settings.ReplyToEmail))
        {
            message.ReplyToList.Add(new MailAddress(settings.ReplyToEmail));
        }

        using var client = new SmtpClient(settings.Host, settings.Port)
        {
            EnableSsl = settings.EnableSsl,
            Timeout = (int)SendTimeout.TotalMilliseconds
        };

        if (!string.IsNullOrWhiteSpace(settings.Username))
        {
            client.Credentials = new NetworkCredential(settings.Username, settings.Password);
        }

        try
        {
            // SmtpClient.Timeout only covers synchronous sends, so the async send
            // needs its own deadline: one hung connection must not stall the worker.
            using var sendDeadline = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken);
            sendDeadline.CancelAfter(SendTimeout);
            await client.SendMailAsync(message, sendDeadline.Token);
        }
        catch (OperationCanceledException) when (!cancellationToken.IsCancellationRequested)
        {
            _logger.LogError(
                "Email to {Email} timed out after {Seconds:0}s via {Host}:{Port}",
                email,
                SendTimeout.TotalSeconds,
                settings.Host,
                settings.Port);
            throw new TimeoutException($"SMTP send timed out after {SendTimeout.TotalSeconds:0}s.");
        }
        catch (Exception exception) when (exception is not OperationCanceledException)
        {
            _logger.LogError(exception, "Failed to send email to {Email} via {Host}:{Port}", email, settings.Host, settings.Port);
            throw;
        }
    }

    private static string BuildNotificationSubject(string title)
    {
        var cleanTitle = title.Replace("\r", " ").Replace("\n", " ").Trim();
        if (cleanTitle.Length > 120)
        {
            cleanTitle = cleanTitle[..117] + "...";
        }

        return $"MoveVN - {cleanTitle}";
    }

    private static string BuildNotificationEmailBody(string recipientName, string title, string body)
    {
        var safeName = string.IsNullOrWhiteSpace(recipientName) ? "bạn" : recipientName.Trim();

        return $$"""
        <div style="font-family:Arial,sans-serif;line-height:1.6;color:#111827;max-width:620px;margin:0 auto">
            <div style="border-bottom:3px solid #7c3aed;padding:18px 0">
                <h2 style="margin:0;color:#4c1d95">MoveVN</h2>
                <p style="margin:6px 0 0;color:#6b7280">Thông báo mới từ hệ thống</p>
            </div>
            <div style="padding:22px 0">
                <p>Xin chào <strong>{{WebUtility.HtmlEncode(safeName)}}</strong>,</p>
                <h3 style="margin:12px 0;color:#111827">{{WebUtility.HtmlEncode(title)}}</h3>
                <p style="white-space:pre-line">{{Linkify(WebUtility.HtmlEncode(body))}}</p>
                <p>Vui lòng đăng nhập MoveVN để xem chi tiết và thực hiện các thao tác cần thiết.</p>
            </div>
            <p style="border-top:1px solid #e5e7eb;padding-top:14px;color:#6b7280;font-size:12px">
                Email này được gửi từ hệ thống MoveVN. Nếu bạn không thực hiện thao tác này, vui lòng bỏ qua email.
            </p>
        </div>
        """;
    }

    private static string Linkify(string htmlEncodedText) => Regex.Replace(
        htmlEncodedText,
        @"https?://[^\s&lt;]+",
        match => $"<a href=\"{match.Value}\" style=\"color:#4c1d95;font-weight:600\">{match.Value}</a>",
        RegexOptions.CultureInvariant);

    private static string BuildDepositEmailBody(string customerName, string bookingCode, string vehicleName, decimal depositAmount)
    {
        return $$"""
        <div style="font-family:Arial,sans-serif;line-height:1.5;color:#111827;max-width:600px;margin:0 auto">
            <h2 style="color:#2563eb">MoveVN - Yêu cầu đặt cọc</h2>
            <p>Xin chào <strong>{{WebUtility.HtmlEncode(customerName)}}</strong>,</p>
            <p>Chủ xe đã <strong style="color:#16a34a">duyệt</strong> đơn thuê của bạn.</p>
            <p>Vui lòng chuyển khoản tiền cọc để xác nhận đơn:</p>
            <div style="background:#f3f4f6;padding:16px;border-radius:8px;margin:16px 0">
                <p><strong>Mã đơn:</strong> {{WebUtility.HtmlEncode(bookingCode)}}</p>
                <p><strong>Xe:</strong> {{WebUtility.HtmlEncode(vehicleName)}}</p>
                <p><strong>Số tiền cọc:</strong> <span style="font-size:24px;font-weight:700;color:#dc2626">{{depositAmount:N0}} VNĐ</span></p>
            </div>
            <p>Sau khi thanh toán, vui lòng xác nhận trên ứng dụng để hoàn tất.</p>
            <p style="color:#6b7280;font-size:12px">MoveVN - Nền tảng cho thuê xe uy tín</p>
        </div>
        """;
    }

    private static string BuildOtpEmailBody(string otp, string purpose)
    {
        return $$"""
        <div style="font-family:Arial,sans-serif;line-height:1.5;color:#111827">
            <h2>MoveVN verification code</h2>
            <p>Your OTP for <strong>{{WebUtility.HtmlEncode(OtpPurposeLabels.GetLabel(purpose))}}</strong> is:</p>
            <p style="font-size:28px;font-weight:700;letter-spacing:4px">{{WebUtility.HtmlEncode(otp)}}</p>
            <p>This code is valid for 10 minutes. If it expires, request a new OTP.</p>
        </div>
        """;
    }

    private sealed record SmtpSettings(
        string Host,
        int Port,
        string FromEmail,
        string FromName,
        string? ReplyToEmail,
        bool EnableSsl,
        string? Username,
        string? Password);
}
