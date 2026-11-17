using MoveVN.Domain.Documents;
using MoveVN.Domain.Entities;

namespace MoveVN.Application.Modules.Notifications.Interfaces;

public interface IRemotePushRepository
{
    Task<string?> GetSessionAsync(long userId, string? accessTokenJti, CancellationToken ct);
    Task RegisterAsync(long userId, string sessionId, string deviceId, string token, string platform, CancellationToken ct);
    Task UnregisterAsync(long userId, string deviceId, CancellationToken ct);
    Task<IReadOnlyList<Notification>> GetCandidatesAsync(long afterId, DateTime since, CancellationToken ct);
    Task<IReadOnlyList<string>> GetTokensAsync(Notification notification, CancellationToken ct);
    Task EnqueueAsync(PushDeliveryDocument delivery, CancellationToken ct);
    Task<PushDeliveryDocument?> LeaseAsync(DateTime now, CancellationToken ct);
    Task<Notification?> GetDeliverableAsync(PushDeliveryDocument delivery, CancellationToken ct);
    Task DeactivateTokenAsync(string token, CancellationToken ct);
    Task SaveDeliveryAsync(PushDeliveryDocument delivery, CancellationToken ct);
}
