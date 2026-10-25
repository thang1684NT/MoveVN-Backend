using Microsoft.EntityFrameworkCore;
using MoveVN.Application.Modules.GpsTracking.Interfaces;
using MoveVN.Domain.Entities;
using MoveVN.Infrastructure.Persistence;

namespace MoveVN.Infrastructure.Persistence.Repositories;

public class TrackingSessionRepository : ITrackingSessionRepository
{
    private readonly AppDbContext _context;

    public TrackingSessionRepository(AppDbContext context)
    {
        _context = context;
    }

    public Task<TrackingSession?> GetByBookingIdAsync(long bookingId, CancellationToken cancellationToken = default)
        => _context.TrackingSessions.FirstOrDefaultAsync(session => session.BookingId == bookingId, cancellationToken);

    public async Task AddAsync(TrackingSession session, CancellationToken cancellationToken = default)
        => await _context.TrackingSessions.AddAsync(session, cancellationToken);

    public void Update(TrackingSession session) => _context.TrackingSessions.Update(session);

    public Task<List<TrackingSession>> GetOpenSessionsAsync(CancellationToken cancellationToken = default)
        => _context.TrackingSessions
            .Where(session => session.EndedAt == null)
            .ToListAsync(cancellationToken);

    public Task<TripSummary?> GetSummaryByBookingIdAsync(long bookingId, CancellationToken cancellationToken = default)
        => _context.TripSummaries.FirstOrDefaultAsync(summary => summary.BookingId == bookingId, cancellationToken);

    public async Task AddSummaryAsync(TripSummary summary, CancellationToken cancellationToken = default)
        => await _context.TripSummaries.AddAsync(summary, cancellationToken);

    public Task<int> SaveChangesAsync(CancellationToken cancellationToken = default)
        => _context.SaveChangesAsync(cancellationToken);
}
