using MoveVN.Domain.Entities;

namespace MoveVN.Application.Modules.GpsTracking.Interfaces;

public interface ITrackingSessionRepository
{
    Task<TrackingSession?> GetByBookingIdAsync(long bookingId, CancellationToken cancellationToken = default);
    Task AddAsync(TrackingSession session, CancellationToken cancellationToken = default);
    void Update(TrackingSession session);

    /// <summary>Các phiên chưa kết thúc (EndedAt == null) — dùng cho quét stale booking.</summary>
    Task<List<TrackingSession>> GetOpenSessionsAsync(CancellationToken cancellationToken = default);

    Task<TripSummary?> GetSummaryByBookingIdAsync(long bookingId, CancellationToken cancellationToken = default);
    Task AddSummaryAsync(TripSummary summary, CancellationToken cancellationToken = default);
    Task<int> SaveChangesAsync(CancellationToken cancellationToken = default);
}
