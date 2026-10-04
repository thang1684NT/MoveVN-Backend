using Hangfire;
using MoveVN.Application.Modules.Assistant;

namespace MoveVN.Api.Services;

public sealed class AssistantJob(IAssistantProcessor processor, IConfiguration configuration)
{
    public Task RunAsync(CancellationToken ct) => configuration.GetValue<bool>("Assistant:StorageMaintenance") ? Task.CompletedTask : processor.ProcessPendingAsync(ct);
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
        await foreach (var _ in scheduler.ReadAsync(stoppingToken))
        {
            try
            {
                await using var scope = scopes.CreateAsyncScope();
                await scope.ServiceProvider.GetRequiredService<IAssistantProcessor>().ProcessPendingAsync(stoppingToken);
            }
            catch (OperationCanceledException) when (stoppingToken.IsCancellationRequested) { break; }
            catch (Exception ex) { logger.LogWarning("Assistant worker failed ({Type}); durable sweep will retry", ex.GetType().Name); }
        }
    }
}
