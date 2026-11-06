using Hangfire;
using MoveVN.Application.Modules.Assistant;
using MoveVN.Infrastructure.Services.Assistant;

namespace MoveVN.Api.Services;

public sealed class AssistantJob(IAssistantProcessor processor, IConfiguration configuration,
    MoveVN.Infrastructure.Services.Assistant.AssistantCanaryGuard? canary = null, IAssistantSchemaReadiness? readiness = null)
{
    public async Task RunAsync(CancellationToken ct)
    {
        if (configuration.GetValue<bool>("Assistant:StorageMaintenance")) return;
        if (readiness != null && await readiness.CheckAsync(ct) != AssistantSchemaState.Ready) return;
        if (canary != null) await canary.EvaluateAsync(DateTime.UtcNow, ct);
        await processor.ProcessPendingAsync(ct);
    }
}

public sealed class AssistantScheduler : IAssistantScheduler
{
    private readonly System.Threading.Channels.Channel<bool> wake = System.Threading.Channels.Channel.CreateBounded<bool>(
        new System.Threading.Channels.BoundedChannelOptions(1) { SingleReader = true, FullMode = System.Threading.Channels.BoundedChannelFullMode.DropWrite });
    public void WakeUp() => wake.Writer.TryWrite(true);
    public IAsyncEnumerable<bool> ReadAsync(CancellationToken ct) => wake.Reader.ReadAllAsync(ct);
}

public sealed class AssistantWorker(AssistantScheduler scheduler, IServiceScopeFactory scopes, ILogger<AssistantWorker> logger, IConfiguration configuration) : BackgroundService
{
    protected override async Task ExecuteAsync(CancellationToken stoppingToken)
    {
        if (configuration.GetValue<bool>("Assistant:StorageMaintenance")) return;
        scheduler.WakeUp();
        try
        {
            await foreach (var _ in scheduler.ReadAsync(stoppingToken))
            {
                try
                {
                    await using var scope = scopes.CreateAsyncScope();
                    var schema = await scope.ServiceProvider.GetRequiredService<IAssistantSchemaReadiness>().CheckAsync(stoppingToken);
                    if (schema != AssistantSchemaState.Ready) continue; // The scheduled durable sweep retries after deployment repair.
                    await scope.ServiceProvider.GetRequiredService<IAssistantProcessor>().ProcessPendingAsync(stoppingToken);
                    await Task.Delay(500, stoppingToken);
                }
                catch (OperationCanceledException) when (stoppingToken.IsCancellationRequested) { break; }
                catch (Exception ex) { logger.LogWarning("Assistant worker failed ({Type}); durable sweep will retry", ex.GetType().Name); }
            }
        }
        catch (OperationCanceledException) when (stoppingToken.IsCancellationRequested) { }
    }
}
