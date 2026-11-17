using MoveVN.Application.Modules.Notifications.Interfaces;

namespace MoveVN.Api.Services;

public sealed class RemotePushBackgroundService(IServiceScopeFactory scopes, IConfiguration config,
    ILogger<RemotePushBackgroundService> logger) : BackgroundService
{
    protected override async Task ExecuteAsync(CancellationToken stoppingToken)
    {
        if (!config.GetValue("Push:Enabled", false))
        {
            logger.LogInformation("Remote push is disabled. Set Push__Enabled=true after configuring the native app credentials.");
            return;
        }
        while (!stoppingToken.IsCancellationRequested)
        {
            try
            {
                using var scope = scopes.CreateScope();
                await scope.ServiceProvider.GetRequiredService<IRemotePushService>().ProcessAsync(stoppingToken);
            }
            catch (OperationCanceledException) when (stoppingToken.IsCancellationRequested) { break; }
            catch (Exception ex) { logger.LogWarning("Remote push scan failed ({ErrorType}); retrying on next scan", ex.GetType().Name); }
            try { await Task.Delay(TimeSpan.FromSeconds(10), stoppingToken); }
            catch (OperationCanceledException) when (stoppingToken.IsCancellationRequested) { break; }
        }
    }
}
