using Hangfire;
using MoveVN.Application.Common.Interfaces;

namespace MoveVN.Api.Services;

public sealed class VehicleEmbeddingJob
{
    private readonly IAiVehicleSearchClient _aiVehicleSearchClient;
    private readonly ILogger<VehicleEmbeddingJob> _logger;

    public VehicleEmbeddingJob(
        IAiVehicleSearchClient aiVehicleSearchClient,
        ILogger<VehicleEmbeddingJob> logger)
    {
        _aiVehicleSearchClient = aiVehicleSearchClient;
        _logger = logger;
    }

    [AutomaticRetry(Attempts = 5, DelaysInSeconds = [30, 120, 300, 900, 1800], OnAttemptsExceeded = AttemptsExceededAction.Fail)]
    public async Task RunAsync(long vehicleId, CancellationToken cancellationToken)
    {
        try
        {
            var result = await _aiVehicleSearchClient.ReindexVehicleAsync(vehicleId, cancellationToken);
            if (!result.Ok)
                throw new InvalidOperationException(
                    $"Vehicle {vehicleId} embedding was not indexed: {result.Message}");

            _logger.LogInformation(
                "Vehicle embedding indexed. VehicleId={VehicleId}, Model={EmbeddingModel}, ContentHash={ContentHash}",
                vehicleId,
                result.EmbeddingModel,
                result.ContentHash);
        }
        catch (OperationCanceledException) when (cancellationToken.IsCancellationRequested)
        {
            throw;
        }
        catch (Exception exception)
        {
            _logger.LogError(
                exception,
                "Vehicle embedding indexing failed and will be retried. VehicleId={VehicleId}",
                vehicleId);
            throw;
        }
    }
}

public sealed class HangfireVehicleEmbeddingScheduler : IVehicleEmbeddingScheduler
{
    private readonly IBackgroundJobClient _backgroundJobClient;

    public HangfireVehicleEmbeddingScheduler(IBackgroundJobClient backgroundJobClient)
    {
        _backgroundJobClient = backgroundJobClient;
    }

    public void Enqueue(long vehicleId)
    {
        _backgroundJobClient.Enqueue<VehicleEmbeddingJob>(
            job => job.RunAsync(vehicleId, CancellationToken.None));
    }
}
