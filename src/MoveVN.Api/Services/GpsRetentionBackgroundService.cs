using MoveVN.Application.Modules.SystemConfigs.DTOs;
using MoveVN.Application.Modules.SystemConfigs.Interfaces;
using MoveVN.Infrastructure.Persistence.Mongo;

namespace MoveVN.Api.Services;

/// <summary>
/// Admin đổi số ngày lưu điểm GPS trong Cấu hình hệ thống → job này áp TTL mới xuống
/// Mongo (collMod) trong tối đa 10 phút, không cần restart API. Khi giá trị không đổi
/// thì initializer tự bỏ qua nên job không tạo tải.
/// </summary>
public class GpsRetentionBackgroundService : BackgroundService
{
    private static readonly TimeSpan ScanInterval = TimeSpan.FromMinutes(10);

    private readonly IServiceScopeFactory _scopeFactory;
    private readonly ILogger<GpsRetentionBackgroundService> _logger;

    public GpsRetentionBackgroundService(IServiceScopeFactory scopeFactory, ILogger<GpsRetentionBackgroundService> logger)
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
            var initializer = scope.ServiceProvider.GetService<MongoIndexInitializer>();
            if (initializer is null)
            {
                return; // MongoDB không được cấu hình
            }

            var systemConfigService = scope.ServiceProvider.GetService<ISystemConfigService>();
            var retentionDays = systemConfigService is null
                ? SystemConfigKeys.GpsRetentionDaysDefault
                : await systemConfigService.GetIntAsync(SystemConfigKeys.GpsRetentionDays, SystemConfigKeys.GpsRetentionDaysDefault);
            await initializer.ApplyGpsRetentionAsync(retentionDays, cancellationToken);
        }
        catch (OperationCanceledException) when (cancellationToken.IsCancellationRequested)
        {
            throw;
        }
        catch (Exception exception)
        {
            _logger.LogWarning(exception, "GPS retention refresh failed.");
        }
    }
}
