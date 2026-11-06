using MoveVN.Application.Modules.AvailabilityAlerts.Interfaces;

namespace MoveVN.Api.Services;

public class VehicleAvailabilityAlertBackgroundService(IServiceScopeFactory scopes,
    ILogger<VehicleAvailabilityAlertBackgroundService> logger) : BackgroundService
{
    protected override async Task ExecuteAsync(CancellationToken stoppingToken)
    {
        using var timer = new PeriodicTimer(TimeSpan.FromMinutes(1));
        try
        {
            do
            {
                try
                {
                    using var scope = scopes.CreateScope();
                    await scope.ServiceProvider.GetRequiredService<IVehicleAvailabilityAlertService>().ScanAsync(stoppingToken);
                }
                catch (OperationCanceledException) when (stoppingToken.IsCancellationRequested) { return; }
                catch (Exception ex) { logger.LogWarning(ex, "Vehicle availability scan failed; retrying next minute"); }
            } while (await timer.WaitForNextTickAsync(stoppingToken));
        }
        catch (OperationCanceledException) when (stoppingToken.IsCancellationRequested) { }
    }
}
