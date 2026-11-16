using System.Text.Json;
using Microsoft.EntityFrameworkCore;
using MoveVN.Application.Common;
using MoveVN.Application.Common.Interfaces;
using MoveVN.Infrastructure.Persistence;
using MoveVN.Infrastructure.Services;

namespace MoveVN.Api.Services;

public class EmailDeliveryBackgroundService : BackgroundService
{
    private static readonly TimeSpan PollInterval = TimeSpan.FromSeconds(3);
    private static readonly TimeSpan ProcessingTimeout = TimeSpan.FromMinutes(10);
    private static readonly TimeSpan OtpValidity = TimeSpan.FromMinutes(10);
    private const int BatchSize = 20;
    private const int MaxConcurrentDeliveries = 3;
    private readonly IServiceScopeFactory _scopeFactory;
    private readonly ILogger<EmailDeliveryBackgroundService> _logger;

    public EmailDeliveryBackgroundService(
        IServiceScopeFactory scopeFactory,
        ILogger<EmailDeliveryBackgroundService> logger)
    {
        _scopeFactory = scopeFactory;
        _logger = logger;
    }

    protected override async Task ExecuteAsync(CancellationToken stoppingToken)
    {
        try
        {
            await ProcessBatchSafelyAsync(stoppingToken);
            using var timer = new PeriodicTimer(PollInterval);

            while (await timer.WaitForNextTickAsync(stoppingToken))
            {
                await ProcessBatchSafelyAsync(stoppingToken);
            }
        }
        catch (OperationCanceledException) when (stoppingToken.IsCancellationRequested)
        {
            // Normal host shutdown.
        }
    }

    private async Task ProcessBatchSafelyAsync(CancellationToken cancellationToken)
    {
        try
        {
            await RecoverStaleJobsAsync(cancellationToken);

            // Keep draining while the queue is full so a backlog does not add a poll
            // interval between batches; OTP mail only waits for the current batch.
            while (!cancellationToken.IsCancellationRequested)
            {
                var emailLogIds = await ClaimBatchAsync(cancellationToken);
                if (emailLogIds.Count == 0)
                {
                    return;
                }

                await DeliverBatchAsync(emailLogIds, cancellationToken);

                if (emailLogIds.Count < BatchSize)
                {
                    return;
                }
            }
        }
        catch (OperationCanceledException) when (cancellationToken.IsCancellationRequested)
        {
            throw;
        }
        catch (Exception exception)
        {
            _logger.LogError(exception, "Email delivery worker failed while processing a batch.");
        }
    }

    private async Task RecoverStaleJobsAsync(CancellationToken cancellationToken)
    {
        using var scope = _scopeFactory.CreateScope();
        var dbContext = scope.ServiceProvider.GetRequiredService<AppDbContext>();
        var staleBefore = DateTime.UtcNow.Subtract(ProcessingTimeout);
        await dbContext.EmailLogs
            .Where(log => log.Status == "Processing" && log.ProcessingStartedAt < staleBefore)
            .ExecuteUpdateAsync(setters => setters
                .SetProperty(log => log.Status, "Retry")
                .SetProperty(log => log.NextAttemptAt, DateTime.UtcNow)
                .SetProperty(log => log.ProcessingStartedAt, (DateTime?)null)
                .SetProperty(log => log.UpdatedAt, DateTime.UtcNow), cancellationToken);
    }

    private async Task<List<long>> ClaimBatchAsync(CancellationToken cancellationToken)
    {
        using var scope = _scopeFactory.CreateScope();
        var dbContext = scope.ServiceProvider.GetRequiredService<AppDbContext>();
        var now = DateTime.UtcNow;
        await using var transaction = await dbContext.Database.BeginTransactionAsync(cancellationToken);
        var jobs = await dbContext.EmailLogs
            .FromSqlInterpolated($"""
                SELECT *
                FROM "EmailLogs"
                WHERE status IN ('Pending', 'Retry')
                  AND next_attempt_at <= {now}
                  AND attempt_count < max_attempts
                ORDER BY (email_type = 'Otp') DESC, next_attempt_at, id
                FOR UPDATE SKIP LOCKED
                LIMIT {BatchSize}
                """)
            .ToListAsync(cancellationToken);

        foreach (var job in jobs)
        {
            job.Status = "Processing";
            job.ProcessingStartedAt = now;
            job.UpdatedAt = now;
        }
        await dbContext.SaveChangesAsync(cancellationToken);
        await transaction.CommitAsync(cancellationToken);
        return jobs.Select(job => job.Id).ToList();
    }

    private Task DeliverBatchAsync(IReadOnlyCollection<long> emailLogIds, CancellationToken cancellationToken)
        => Parallel.ForEachAsync(
            emailLogIds,
            new ParallelOptions
            {
                MaxDegreeOfParallelism = MaxConcurrentDeliveries,
                CancellationToken = cancellationToken
            },
            async (emailLogId, token) =>
            {
                try
                {
                    await DeliverAsync(emailLogId, token);
                }
                catch (OperationCanceledException) when (token.IsCancellationRequested)
                {
                    throw;
                }
                catch (Exception exception)
                {
                    // One broken job must not cancel the rest of the claimed batch.
                    _logger.LogError(exception, "Unexpected failure delivering email {EmailLogId}.", emailLogId);
                }
            });

    private async Task DeliverAsync(long emailLogId, CancellationToken cancellationToken)
    {
        using var scope = _scopeFactory.CreateScope();
        var dbContext = scope.ServiceProvider.GetRequiredService<AppDbContext>();
        var smtpSender = scope.ServiceProvider.GetRequiredService<SmtpEmailSender>();
        var accountResolver = scope.ServiceProvider.GetRequiredService<IEmailAccountResolver>();
        var emailLog = await dbContext.EmailLogs.SingleOrDefaultAsync(
            log => log.Id == emailLogId,
            cancellationToken);
        if (emailLog is null || emailLog.Status != "Processing")
        {
            return;
        }

        var now = DateTime.UtcNow;
        var emailAccount = emailLog.EmailAccountId is long accountId
            ? await accountResolver.GetByIdAsync(accountId, cancellationToken)
            : await accountResolver.ResolveAsync(emailLog.EmailType, cancellationToken);

        try
        {
            if (emailAccount is not null && !EmailAccountQuota.HasAvailable(emailAccount, now))
            {
                throw new EmailDeliverySkippedException(
                    $"Email account '{emailAccount.Code}' is inactive or has reached its daily quota.");
            }

            emailLog.AttemptCount++;
            emailLog.EmailAccountId = emailAccount?.Id ?? emailLog.EmailAccountId;
            var otpPurpose = emailLog.EmailType == "Otp" ? ReadOtpPurpose(emailLog.PayloadJson) : null;
            await smtpSender.DeliverQueuedAsync(emailLog, emailAccount, cancellationToken);
            emailLog.Status = "Sent";
            emailLog.SentAt = DateTime.UtcNow;
            emailLog.LastError = null;
            emailLog.PayloadJson = null;

            if (otpPurpose is not null)
            {
                try
                {
                    await ExtendOtpValidityAsync(dbContext, emailLog.RecipientEmail, otpPurpose, cancellationToken);
                }
                catch (Exception exception) when (exception is not OperationCanceledException)
                {
                    // The mail was already delivered; never retry it because of this bookkeeping.
                    _logger.LogWarning(exception, "Could not extend OTP validity for {Email}.", emailLog.RecipientEmail);
                }
            }

            if (emailAccount is not null)
            {
                var nextResetAt = EmailAccountQuota.NextResetAt(now);
                await dbContext.EmailAccounts
                    .Where(account => account.Id == emailAccount.Id)
                    .ExecuteUpdateAsync(setters => setters
                        .SetProperty(account => account.SentToday, account =>
                            account.QuotaResetAt <= now ? 1 : account.SentToday + 1)
                        .SetProperty(account => account.QuotaResetAt, account =>
                            account.QuotaResetAt <= now ? nextResetAt : account.QuotaResetAt)
                        .SetProperty(account => account.UpdatedAt, now), CancellationToken.None);
            }
        }
        catch (EmailDeliverySkippedException exception)
        {
            emailLog.Status = "Skipped";
            emailLog.LastError = Truncate(exception.Message, 4000);
            emailLog.PayloadJson = null;
        }
        catch (OperationCanceledException) when (cancellationToken.IsCancellationRequested)
        {
            emailLog.Status = "Retry";
            emailLog.NextAttemptAt = DateTime.UtcNow;
            throw;
        }
        catch (Exception exception)
        {
            emailLog.LastError = Truncate(exception.Message, 4000);
            if (emailLog.AttemptCount >= emailLog.MaxAttempts)
            {
                emailLog.Status = "Failed";
                emailLog.PayloadJson = null;
            }
            else
            {
                emailLog.Status = "Retry";
                emailLog.NextAttemptAt = DateTime.UtcNow.Add(GetRetryDelay(emailLog.AttemptCount));
            }

            _logger.LogWarning(
                exception,
                "Email {EmailLogId} delivery attempt {Attempt}/{MaxAttempts} failed.",
                emailLog.Id,
                emailLog.AttemptCount,
                emailLog.MaxAttempts);
        }
        finally
        {
            emailLog.ProcessingStartedAt = null;
            emailLog.UpdatedAt = DateTime.UtcNow;
            await dbContext.SaveChangesAsync(CancellationToken.None);
        }
    }

    // An OTP only expires after it actually reaches the inbox: a queued mail can be
    // delivered minutes after the code was created, so the validity window starts at
    // successful delivery instead of at creation.
    private static async Task ExtendOtpValidityAsync(
        AppDbContext dbContext,
        string email,
        string purpose,
        CancellationToken cancellationToken)
    {
        var normalizedEmail = email.Trim().ToLowerInvariant();
        var latest = await dbContext.OtpCodes
            .Where(code => code.Email == normalizedEmail && code.Purpose == purpose && !code.IsUsed)
            .OrderByDescending(code => code.CreatedAt)
            .FirstOrDefaultAsync(cancellationToken);

        if (latest is null)
        {
            return;
        }

        var expiresAt = DateTime.UtcNow.Add(OtpValidity);
        if (latest.ExpiresAt < expiresAt)
        {
            latest.ExpiresAt = expiresAt;
        }
    }

    private static string? ReadOtpPurpose(string? payloadJson)
    {
        if (string.IsNullOrWhiteSpace(payloadJson))
        {
            return null;
        }

        try
        {
            return JsonSerializer.Deserialize<OtpPayload>(payloadJson)?.Purpose;
        }
        catch (JsonException)
        {
            return null;
        }
    }

    private sealed record OtpPayload(string Purpose);

    private static TimeSpan GetRetryDelay(int attemptCount)
        => TimeSpan.FromMinutes(Math.Pow(2, Math.Max(0, attemptCount - 1)));

    private static string Truncate(string value, int maxLength)
        => value.Length <= maxLength ? value : value[..maxLength];
}
