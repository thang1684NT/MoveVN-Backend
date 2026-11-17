using System.Globalization;
using System.Security.Cryptography;
using System.Text;
using System.Text.RegularExpressions;
using Microsoft.Extensions.Logging;
using MoveVN.Application.Modules.Notifications.Interfaces;
using MoveVN.Domain.Documents;

namespace MoveVN.Application.Modules.Notifications.Services;

public sealed class RemotePushService(IRemotePushRepository repository, IRemotePushSender sender,
    ILogger<RemotePushService> logger) : IRemotePushService
{
    public static bool IsExpoToken(string token) => token.Length <= 256 && Regex.IsMatch(token,
        @"^(ExponentPushToken|ExpoPushToken)\[[A-Za-z0-9_-]+\]$", RegexOptions.CultureInvariant);

    public static string DeliveryId(long notificationId, string token) =>
        Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes($"{notificationId}:{token}")));

    public async Task<bool> RegisterAsync(long userId, string? accessTokenJti, string deviceId,
        string token, string platform, CancellationToken ct)
    {
        var session = await repository.GetSessionAsync(userId, accessTokenJti, ct);
        if (string.IsNullOrWhiteSpace(session)) return false;
        await repository.RegisterAsync(userId, session, deviceId, token, platform, ct);
        return true;
    }

    public Task UnregisterAsync(long userId, string deviceId, CancellationToken ct) => repository.UnregisterAsync(userId, deviceId, ct);

    public async Task ProcessAsync(CancellationToken ct)
    {
        // Scan committed notifications, never a booking transaction that might still roll back.
        var since = DateTime.UtcNow.AddDays(-1);
        long cursor = 0;
        while (true)
        {
            var batch = await repository.GetCandidatesAsync(cursor, since, ct);
            if (batch.Count == 0) break;
            foreach (var notification in batch)
            {
                var tokens = await repository.GetTokensAsync(notification, ct);
                foreach (var token in tokens.Distinct().Where(IsExpoToken))
                    await repository.EnqueueAsync(new PushDeliveryDocument
                    {
                        Id = DeliveryId(notification.Id, token), NotificationId = notification.Id,
                        UserId = notification.UserId.ToString(CultureInfo.InvariantCulture), Token = token,
                        NextAttemptAt = DateTime.UtcNow, ExpiresAt = DateTime.UtcNow.AddDays(7)
                    }, ct);
            }
            cursor = batch[^1].Id;
        }

        for (var i = 0; i < 100; i++)
        {
            var job = await repository.LeaseAsync(DateTime.UtcNow, ct);
            if (job is null) break;
            await DeliverAsync(job, ct);
        }
    }

    private async Task DeliverAsync(PushDeliveryDocument job, CancellationToken ct)
    {
        try
        {
            RemotePushResult result;
            if (job.ReceiptId is not null)
            {
                // A message already accepted by Expo must never be sent again during a receipt retry.
                result = await sender.GetReceiptAsync(job.ReceiptId, ct);
            }
            else
            {
                var notification = await repository.GetDeliverableAsync(job, ct);
                if (notification is null)
                {
                    job.Status = "skipped";
                    job.Error = "Read, expired, inactive account or unregistered device";
                    await SaveAsync(job, ct);
                    return;
                }
                result = await sender.SendAsync(job.Token, notification, ct);
            }

            if (result.Success)
            {
                job.Error = null;
                job.Attempts = 0;
                if (job.ReceiptId is not null) job.Status = "sent";
                else
                {
                    job.ReceiptId = result.ReceiptId ?? throw new InvalidOperationException("Push ticket missing receipt ID");
                    job.Status = "receipt";
                    job.NextAttemptAt = DateTime.UtcNow.AddMinutes(15);
                }
                await SaveAsync(job, ct);
                return;
            }

            if (result.Error == "DeviceNotRegistered") await repository.DeactivateTokenAsync(job.Token, ct);
            if (result.Error is "DeviceNotRegistered" or "MessageTooBig" or "MismatchSenderId" or "InvalidCredentials")
            {
                job.Status = "failed";
                job.Error = result.Error;
                logger.LogWarning("Remote push rejected: {Code}", result.Error);
                await SaveAsync(job, ct);
                return;
            }
            throw new InvalidOperationException("Push provider temporarily unavailable");
        }
        catch (OperationCanceledException) when (ct.IsCancellationRequested) { throw; }
        catch (Exception ex)
        {
            job.Attempts++;
            job.Error = ex.GetType().Name;
            if (job.Attempts >= 5) job.Status = "failed";
            job.NextAttemptAt = DateTime.UtcNow.AddSeconds(30 * Math.Pow(2, job.Attempts));
            // Never log device tokens or response bodies.
            logger.LogWarning("Remote push {NotificationId} attempt {Attempt} failed ({ErrorType})", job.NotificationId, job.Attempts, job.Error);
            await SaveAsync(job, ct);
        }
    }

    private Task SaveAsync(PushDeliveryDocument job, CancellationToken ct)
    {
        job.LeaseUntil = null;
        return repository.SaveDeliveryAsync(job, ct);
    }
}
