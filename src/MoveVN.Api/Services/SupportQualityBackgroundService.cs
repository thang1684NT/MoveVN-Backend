using MoveVN.Application.Modules.SupportQuality;

namespace MoveVN.Api.Services;

public sealed class SupportQualityBackgroundService(IServiceScopeFactory scopes, ILogger<SupportQualityBackgroundService> logger) : BackgroundService
{
    protected override async Task ExecuteAsync(CancellationToken stoppingToken)
    {
        using var timer = new PeriodicTimer(TimeSpan.FromSeconds(30));
        try
        {
            do
            {
                try
                {
                    using var scope = scopes.CreateScope();
                    await scope.ServiceProvider.GetRequiredService<ISupportQualityProcessor>().TickAsync(stoppingToken);
                }
                catch (Exception ex) when (ex is not OperationCanceledException)
                { logger.LogError(ex, "Support quality scan failed; reminders will retry on the next scan."); }
            } while (await timer.WaitForNextTickAsync(stoppingToken));
        }
        catch (OperationCanceledException) when (stoppingToken.IsCancellationRequested) { }
    }
}
