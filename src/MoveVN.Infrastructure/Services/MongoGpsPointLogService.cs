using MongoDB.Driver;
using MoveVN.Application.Modules.GpsTracking.Interfaces;
using MoveVN.Domain.Documents;
using MoveVN.Infrastructure.Persistence.Mongo;

namespace MoveVN.Infrastructure.Services;

/// <summary>
/// Ghi log điểm GPS vào MongoDB collection "gps_points" (time-series + TTL).
/// Ghi không theo thứ tự (IsOrdered = false): lỗi 1 điểm không chặn các điểm còn lại.
/// </summary>
public class MongoGpsPointLogService : IGpsPointLogService
{
    private readonly MongoDbContext _context;

    public MongoGpsPointLogService(MongoDbContext context)
    {
        _context = context;
    }

    public async Task AddPointsAsync(IEnumerable<GpsPointDocument> points, CancellationToken cancellationToken = default)
    {
        var documents = points.ToList();
        if (documents.Count == 0)
        {
            return;
        }

        await _context.GpsPoints.InsertManyAsync(documents, new InsertManyOptions { IsOrdered = false }, cancellationToken);
    }

    public Task<List<GpsPointDocument>> GetRouteAsync(long bookingId, DateTime? from, DateTime? to, int limit, CancellationToken cancellationToken = default)
    {
        var filter = BuildBookingFilter(bookingId, from, to);
        return _context.GpsPoints
            .Find(filter)
            .SortBy(point => point.Timestamp)
            .Limit(Math.Max(1, limit))
            .ToListAsync(cancellationToken);
    }

    public Task<List<GpsPointDocument>> GetPointsAsync(long bookingId, DateTime from, DateTime to, CancellationToken cancellationToken = default)
        => _context.GpsPoints
            .Find(BuildBookingFilter(bookingId, from, to))
            .SortBy(point => point.Timestamp)
            .ToListAsync(cancellationToken);

    private static FilterDefinition<GpsPointDocument> BuildBookingFilter(long bookingId, DateTime? from, DateTime? to)
    {
        var filters = new List<FilterDefinition<GpsPointDocument>>
        {
            Builders<GpsPointDocument>.Filter.Eq("Meta.BookingId", bookingId),
        };
        if (from is { } fromTime)
        {
            filters.Add(Builders<GpsPointDocument>.Filter.Gte(point => point.Timestamp, fromTime));
        }
        if (to is { } toTime)
        {
            filters.Add(Builders<GpsPointDocument>.Filter.Lte(point => point.Timestamp, toTime));
        }

        return Builders<GpsPointDocument>.Filter.And(filters);
    }
}
