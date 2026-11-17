namespace MoveVN.Application.Modules.Notifications.Interfaces;

public interface IRemotePushService
{
    Task ProcessAsync(CancellationToken ct);
    Task<bool> RegisterAsync(long userId, string? accessTokenJti, string deviceId, string token, string platform, CancellationToken ct);
    Task UnregisterAsync(long userId, string deviceId, CancellationToken ct);
}
