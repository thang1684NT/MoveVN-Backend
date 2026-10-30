using MoveVN.Application.Modules.GpsTracking.Interfaces;
using MoveVN.Application.Modules.GpsTracking.Services;

namespace MoveVN.Api.Services;

/// <summary>
/// Quét định kỳ các phiên tracking đang mở:
/// - Booking đã rời trạng thái đang thuê → kết thúc phiên + tính tổng hợp chuyến.
/// - Phiên Active không nhận điểm quá StaleAfterSeconds → đánh dấu Stale + báo chủ xe.
/// </summary>
public class GpsStaleCheckBackgroundService : BackgroundService
{
    private static readonly TimeSpan ScanInterval = TimeSpan.FromSeconds(60);

    private readonly IServiceScopeFactory _scopeFactory;
    private readonly ILogger<GpsStaleCheckBackgroundService> _logger;

    public GpsStaleCheckBackgroundService(IServiceScopeFactory scopeFactory, ILogger<GpsStaleCheckBackgroundService> logger)
    {
        _scopeFactory = scopeFactory;
        _logger = logger;
    }

    protected override async Task ExecuteAsync(CancellationToken stoppingToken)
    {
        try
        {
            while (!stoppingToken.IsCancellationRequested)
            {
                await Task.Delay(ScanInterval, stoppingToken);
                await RunSafelyAsync(stoppingToken);
            }
        }
        catch (OperationCanceledException) when (stoppingToken.IsCancellationRequested)
        {
            // Normal host shutdown.
        }
    }

    private async Task RunSafelyAsync(CancellationToken cancellationToken)
    {
        try
        {
            using var scope = _scopeFactory.CreateScope();
            var gpsTrackingService = scope.ServiceProvider.GetRequiredService<IGpsTrackingService>();
            await gpsTrackingService.CheckSessionsAsync(cancellationToken);
        }
        catch (OperationCanceledException) when (cancellationToken.IsCancellationRequested)
        {
            throw;
        }
        catch (Exception exception)
        {
            _logger.LogWarning(exception, "GPS stale check job failed.");
        }
    }
}
