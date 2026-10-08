using MoveVN.Domain.Entities;

namespace MoveVN.Application.Modules.Disputes.Interfaces;

public interface ITrafficFineRepository
{
    Task<TrafficFineCase?> GetByDisputeIdAsync(long disputeId, CancellationToken ct);
    Task<bool> NoticeExistsAsync(string noticeKey, CancellationToken ct);
    Task AddAsync(TrafficFineCase fine, CancellationToken ct);
    Task<DateTime?> GetConfirmedPickupAtAsync(long bookingId, CancellationToken ct);
    Task<List<TrafficFineCase>> GetReminderBatchAsync(DateTime through, long afterId, int limit, CancellationToken ct);
}
