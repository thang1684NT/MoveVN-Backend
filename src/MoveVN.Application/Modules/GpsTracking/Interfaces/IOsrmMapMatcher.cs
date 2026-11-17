namespace MoveVN.Application.Modules.GpsTracking.Interfaces;

/// <summary>
/// Map matching: snap chuỗi tọa độ GPS thô vào lưới đường (OSRM / Geoapify)
/// để trả về polyline đi đúng theo đường xe chạy thay vì nối thẳng từng điểm.
/// </summary>
public interface IOsrmMapMatcher
{
    /// <param name="latLngs">Chuỗi điểm [lat,lng] theo thứ tự thời gian (≤ 1.000 điểm).</param>
    /// <param name="timestampsUtc">Timestamp UTC tương ứng từng điểm (tùy chọn) — giúp matching lọc điểm phi lý.</param>
    /// <returns>Kết quả matching; null nếu match thất bại (caller fallback về nối thẳng).</returns>
    Task<MapMatchResult?> MatchAsync(List<double[]> latLngs, List<DateTime>? timestampsUtc = null, CancellationToken cancellationToken = default);
}

/// <summary>
/// Kết quả map matching:
/// <paramref name="Path"/> là geometry theo mạng đường (có thể vòng xa hơn thực tế và không liền mạch
/// giữa các leg), còn <paramref name="SnappedPoints"/> là vị trí đã snap của TỪNG điểm GPS theo đúng
/// thứ tự thời gian — dùng cho playback vì luôn liền mạch, khớp tiến trình và không bị bắt nhầm
/// lượt khi tuyến khứ hồi/trùng phố.
/// </summary>
public sealed record MapMatchResult(List<double[]> Path, List<double[]>? SnappedPoints);
