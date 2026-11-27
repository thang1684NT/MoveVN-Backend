using Hangfire;
using Hangfire.PostgreSql;

namespace MoveVN.Api.Services;

public sealed class RecurringJobRegistrationService(
    IRecurringJobManager manager,
    ILogger<RecurringJobRegistrationService> logger) : BackgroundService
{
    internal TimeSpan RetryDelay { get; init; } = TimeSpan.FromSeconds(15);

    protected override async Task ExecuteAsync(CancellationToken stoppingToken)
    {
        // Hangfire registration uses synchronous distributed locks. Do not hold
        // up HTTP startup while another instance owns one of these locks.
        await Task.Yield();
        var options = new RecurringJobOptions { TimeZone = TimeZoneInfo.Utc };
        var pending = new Dictionary<string, Action>
        {
            ["assistant-policy-index"] = () => manager.RemoveIfExists("assistant-policy-index"),
            ["assistant-vehicle-index"] = () => manager.RemoveIfExists("assistant-vehicle-index"),
            ["assistant-pending-work"] = () => manager.AddOrUpdate<AssistantJob>(
                "assistant-pending-work", job => job.RunAsync(CancellationToken.None), "* * * * *", options),
            ["booking-auto-cancel"] = () => manager.AddOrUpdate<BookingAutoCancelJob>(
                "booking-auto-cancel", job => job.RunAsync(CancellationToken.None), "*/5 * * * *", options),
            ["inspection-auto-confirm"] = () => manager.AddOrUpdate<InspectionAutoConfirmJob>(
                "inspection-auto-confirm", job => job.RunAsync(CancellationToken.None), "* * * * *", options)
        };

        try
        {
            while (pending.Count > 0)
            {
                foreach (var (id, register) in pending.ToArray())
                {
                    stoppingToken.ThrowIfCancellationRequested();
                    try
                    {
                        register();
                        pending.Remove(id);
                    }
                    catch (PostgreSqlDistributedLockException ex)
                    {
                        logger.LogWarning(ex,
                            "Hangfire recurring job {JobId} is locked. Retrying in {DelaySeconds}s; API startup can continue.",
                            id, RetryDelay.TotalSeconds);
                    }
                }
                if (pending.Count > 0)
                    await Task.Delay(RetryDelay, stoppingToken);
            }
            logger.LogInformation("Hangfire recurring jobs registered successfully.");
        }
        catch (OperationCanceledException) when (stoppingToken.IsCancellationRequested)
        {
            // Normal shutdown while waiting for another instance's lock.
        }
    }
}
