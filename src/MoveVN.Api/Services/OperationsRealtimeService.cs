using Microsoft.AspNetCore.SignalR;
using MoveVN.Api.Hubs;
using MoveVN.Infrastructure.Persistence;

namespace MoveVN.Api.Services;

public sealed class OperationsRealtimeService(OperationsChanges changes, IHubContext<OperationsHub> hub,
    ILogger<OperationsRealtimeService> logger) : BackgroundService
{
    protected override async Task ExecuteAsync(CancellationToken stoppingToken)
    {
        while (await changes.WaitAsync(stoppingToken))
        {
            await Task.Delay(TimeSpan.FromMilliseconds(500), stoppingToken);
            var areas = changes.Take();
            if (areas == OperationsArea.None) continue;
            try
            {
                await hub.Clients.All.SendAsync("operations.changed", new
                {
                    workspace = areas.HasFlag(OperationsArea.Workspace),
                    posts = areas.HasFlag(OperationsArea.Posts)
                }, stoppingToken);
            }
            catch (Exception ex) when (!stoppingToken.IsCancellationRequested)
            {
                logger.LogWarning(ex, "Operations refresh broadcast failed.");
            }
        }
    }
}
