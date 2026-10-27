namespace MoveVN.Application.Modules.GpsTracking.Interfaces;

/// <summary>
/// Map matching qua routing engine (OSRM):snap chuỗi tọa độ GPS thô vào lưới đường
/// OSM để trả về polyline đi đúng theo đường xe chạy thay vì nối thẳng từng điểm.
/// </summary>
public interface IOsrmMapMatcher
{
    /// <param name="latLngs">Chuỗi điểm [lat,lng] theo thứ tự thời gian (≤ 100 điểm).</param>
    /// <returns>Polyline [lat,lng] theo đường phố; null nếu match thất bại (caller fallback về nối thẳng).</returns>
    Task<List<double[]>?> MatchAsync(List<double[]> latLngs, CancellationToken cancellationToken = default);
}
