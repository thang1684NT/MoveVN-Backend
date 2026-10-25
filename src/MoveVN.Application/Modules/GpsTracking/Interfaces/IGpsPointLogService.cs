using MoveVN.Domain.Documents;

namespace MoveVN.Application.Modules.GpsTracking.Interfaces;

/// <summary>
/// Log thô điểm GPS (MongoDB, append-only, TTL 90 ngày). Lỗi ghi log KHÔNG được
/// làm hỏng luồng realtime — caller phải tự try/catch.
/// </summary>
public interface IGpsPointLogService
{
    Task AddPointsAsync(IEnumerable<GpsPointDocument> points, CancellationToken cancellationToken = default);

    /// <summary>Lộ trình theo booking, sắp xếp tăng dần theo thời gian, tối đa limit điểm.</summary>
    Task<List<GpsPointDocument>> GetRouteAsync(long bookingId, DateTime? from, DateTime? to, int limit, CancellationToken cancellationToken = default);

    /// <summary>Toàn bộ điểm trong khoảng thời gian (dùng để tính tổng hợp cuối chuyến).</summary>
    Task<List<GpsPointDocument>> GetPointsAsync(long bookingId, DateTime from, DateTime to, CancellationToken cancellationToken = default);
}
