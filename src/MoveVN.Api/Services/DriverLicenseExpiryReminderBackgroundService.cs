using MoveVN.Infrastructure.Services;

namespace MoveVN.Api.Services;

public sealed class DriverLicenseExpiryReminderBackgroundService(
    IServiceScopeFactory scopes,
    ILogger<DriverLicenseExpiryReminderBackgroundService> logger) : BackgroundService
{
    protected override async Task ExecuteAsync(CancellationToken stoppingToken)
    {
        using var timer = new PeriodicTimer(TimeSpan.FromHours(1));
        try
        {
            do
            {
                try
                {
                    using var scope = scopes.CreateScope();
                    await scope.ServiceProvider.GetRequiredService<DriverLicenseExpiryReminderService>()
                        .SendRemindersAsync(stoppingToken);
                }
                catch (Exception ex) when (ex is not OperationCanceledException)
                {
                    logger.LogError(ex, "Cannot scan driver licence expiry reminders");
                }
            } while (await timer.WaitForNextTickAsync(stoppingToken));
        }
        catch (OperationCanceledException) when (stoppingToken.IsCancellationRequested) { }
    }
}
