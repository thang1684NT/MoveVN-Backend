using MoveVN.Application.Modules.GpsTracking.Interfaces;
using MoveVN.Domain.Documents;

namespace MoveVN.Infrastructure.Services;

/// <summary>
/// Dự phòng khi MONGO_CONNECTION chưa cấu hình: bỏ qua việc ghi log GPS để
/// tính năng tracking realtime vẫn hoạt động (chỉ thiếu lộ trình chi tiết).
/// </summary>
public class NoOpGpsPointLogService : IGpsPointLogService
{
    public Task AddPointsAsync(IEnumerable<GpsPointDocument> points, CancellationToken cancellationToken = default)
        => Task.CompletedTask;

    public Task<List<GpsPointDocument>> GetRouteAsync(long bookingId, DateTime? from, DateTime? to, int limit, CancellationToken cancellationToken = default)
        => Task.FromResult(new List<GpsPointDocument>());

    public Task<List<GpsPointDocument>> GetPointsAsync(long bookingId, DateTime from, DateTime to, CancellationToken cancellationToken = default)
        => Task.FromResult(new List<GpsPointDocument>());
}
