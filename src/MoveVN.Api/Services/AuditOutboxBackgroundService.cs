using MoveVN.Infrastructure.Services;

namespace MoveVN.Api.Services;

public sealed class AuditOutboxBackgroundService(IServiceScopeFactory scopes, ILogger<AuditOutboxBackgroundService> logger) : BackgroundService
{
    protected override async Task ExecuteAsync(CancellationToken stoppingToken)
    {
        using var timer = new PeriodicTimer(TimeSpan.FromSeconds(5));
        try
        {
            do
            {
                try
                {
                    using var scope = scopes.CreateScope();
                    var dispatcher = scope.ServiceProvider.GetRequiredService<AuditOutboxDispatcher>();
                    await dispatcher.ImportLegacyBatchAsync(stoppingToken);
                    await dispatcher.DeliverBatchAsync(stoppingToken);
                }
                catch (Exception ex) when (ex is not OperationCanceledException) { logger.LogError(ex, "Audit delivery scan failed; queued events are retained."); }
            } while (await timer.WaitForNextTickAsync(stoppingToken));
        }
        catch (OperationCanceledException) when (stoppingToken.IsCancellationRequested) { }
    }
}
