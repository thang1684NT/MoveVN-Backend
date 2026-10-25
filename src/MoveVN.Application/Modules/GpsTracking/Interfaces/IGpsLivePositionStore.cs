namespace MoveVN.Application.Modules.GpsTracking.Interfaces;

/// <summary>
/// Vị trí "sống" của một booking, lưu Redis với TTL — key hết hạn tự nhiên hóa
/// logic mất tín hiệu: hết key nghĩa là quá lâu không nhận cập nhật.
/// </summary>
public record GpsLivePosition(
    long BookingId,
    double Latitude,
    double Longitude,
    double? SpeedKmh,
    double? Heading,
    bool IsMock,
    string Status,
    DateTime ServerTimestamp);

public interface IGpsLivePositionStore
{
    Task SetAsync(GpsLivePosition position, TimeSpan ttl, CancellationToken cancellationToken = default);
    Task<GpsLivePosition?> GetAsync(long bookingId, CancellationToken cancellationToken = default);
}
