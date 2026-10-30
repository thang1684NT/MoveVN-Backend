using Microsoft.Extensions.Caching.Memory;
using MoveVN.Application.Modules.GpsTracking.DTOs;
using MoveVN.Application.Modules.GpsTracking.Interfaces;

namespace MoveVN.Application.Modules.GpsTracking.Services;

/// <summary>
/// Lọc nhiễu + giãn nhịp ghi GPS. State giữ trong IMemoryCache theo booking nên nhiều
/// request đồng thời vẫn chia sẻ "lần ghi gần nhất"; evict/restart chỉ làm điểm kế tiếp
/// luôn được ghi (an toàn hơn là mất dữ liệu).
/// </summary>
public class GpsIngestPolicy : IGpsIngestPolicy
{
    /// <summary>Điểm sai số &gt; 100m (trong nhà, toà nhà) không đáng lưu.</summary>
    private const double MaxAccuracyMeters = 100;
    /// <summary>Tốc độ suy ra vượt 200 km/h = điện thoại nhảy vị trí, không phải xe chạy.</summary>
    private const double TeleportSpeedKmh = 200;
    /// <summary>Dưới 3 km/h coi như đứng yên (kèm điều kiện dịch chuyển nhỏ).</summary>
    private const double StationarySpeedKmh = 3;
    private const double StationaryRadiusMeters = 15;
    /// <summary>Đỗ lâu rồi nhích vài mét do nhiễu thì chưa tính là chạy lại.</summary>
    private const double MinResumeMeters = 30;

    private static readonly TimeSpan LogInterval = TimeSpan.FromSeconds(30);
    private static readonly TimeSpan LiveInterval = TimeSpan.FromSeconds(30);
    /// <summary>Postgres chỉ cần biết "còn sống"; stale được đánh giá ở 120s.</summary>
    private static readonly TimeSpan SessionInterval = TimeSpan.FromSeconds(60);
    private static readonly TimeSpan ParkAfter = TimeSpan.FromMinutes(5);
    /// <summary>Khi đỗ rất lâu vẫn ghi 1 điểm/giờ để vệt đường không bị hụt.</summary>
    private static readonly TimeSpan ParkedAnchorInterval = TimeSpan.FromMinutes(60);

    private readonly IMemoryCache _cache;

    public GpsIngestPolicy(IMemoryCache cache)
    {
        _cache = cache;
    }

    public IReadOnlyList<GpsIngestDecision> Evaluate(long bookingId, IReadOnlyList<GpsPointRequest> points, DateTime nowUtc)
    {
        var decisions = new GpsIngestDecision[points.Count];
        if (points.Count == 0)
        {
            return decisions;
        }

        var state = _cache.GetOrCreate(StateKey(bookingId), entry =>
        {
            entry.AbsoluteExpirationRelativeToNow = TimeSpan.FromHours(12);
            entry.SlidingExpiration = TimeSpan.FromHours(2);
            return new IngestState();
        }) ?? new IngestState();

        lock (state)
        {
            for (var index = 0; index < points.Count; index++)
            {
                decisions[index] = EvaluatePoint(state, points[index], nowUtc);
            }
        }

        return decisions;
    }

    private static GpsIngestDecision EvaluatePoint(IngestState state, GpsPointRequest point, DateTime nowUtc)
    {
        var rejected = new GpsIngestDecision(false, false, false, false);
        var isFirstPoint = state.LastAcceptedAt is null;
        var timestamp = NormalizeTimestamp(point.ClientTimestamp, nowUtc);
        if (state.LastAcceptedAt is { } lastAcceptedAt && timestamp < lastAcceptedAt)
        {
            timestamp = lastAcceptedAt; // batch trùng/ngược thời gian: không để delta âm
        }

        // Điểm đầu phiên luôn nhận: cần tạo session + cho chủ xe thấy tín hiệu ngay,
        // kể cả khi GPS trong nhà báo sai số lớn.
        if (!isFirstPoint)
        {
            if (point.AccuracyMeters is > MaxAccuracyMeters)
            {
                return rejected;
            }

            var distanceMeters = HaversineMeters(state.LastLatitude, state.LastLongitude, point.Latitude, point.Longitude);
            var seconds = Math.Max(1, (timestamp - state.LastAcceptedAt!.Value).TotalSeconds);
            if (distanceMeters / seconds * 3.6 > TeleportSpeedKmh)
            {
                return rejected;
            }
        }

        var parkedLongEnough = state.StationarySince is { } stationarySince
            && timestamp - stationarySince >= ParkAfter;

        if (parkedLongEnough)
        {
            var resumeThreshold = Math.Max(MinResumeMeters, 2 * (point.AccuracyMeters ?? state.LastAccuracyMeters ?? 0));
            if (HaversineMeters(state.ParkedLatitude, state.ParkedLongitude, point.Latitude, point.Longitude) > resumeThreshold)
            {
                state.StationarySince = null;
                parkedLongEnough = false;
            }
        }

        var isStationary = (point.SpeedKmh is null || point.SpeedKmh < StationarySpeedKmh)
            && (isFirstPoint || HaversineMeters(state.LastLatitude, state.LastLongitude, point.Latitude, point.Longitude) < StationaryRadiusMeters);
        if (isStationary)
        {
            if (state.StationarySince is null)
            {
                state.StationarySince = timestamp;
                // Neo tại điểm đầu tiên lúc đỗ: nhiễu quanh nhà không làm trôi mốc "chạy lại".
                state.ParkedLatitude = point.Latitude;
                state.ParkedLongitude = point.Longitude;
            }
        }
        else
        {
            state.StationarySince = null;
        }
        parkedLongEnough = state.StationarySince is not null && timestamp - state.StationarySince.Value >= ParkAfter;

        var persistSession = state.LastSessionAt is null || timestamp - state.LastSessionAt.Value >= SessionInterval;
        var persistLive = state.LastLiveAt is null || timestamp - state.LastLiveAt.Value >= LiveInterval;
        var logDue = state.LastLogAt is null || timestamp - state.LastLogAt.Value >= LogInterval;
        var anchorDue = state.LastLogAt is null || timestamp - state.LastLogAt.Value >= ParkedAnchorInterval;
        var persistLog = parkedLongEnough ? anchorDue : logDue;

        state.LastAcceptedAt = timestamp;
        state.LastLatitude = point.Latitude;
        state.LastLongitude = point.Longitude;
        state.LastAccuracyMeters = point.AccuracyMeters ?? state.LastAccuracyMeters;
        if (persistSession) state.LastSessionAt = timestamp;
        if (persistLive) state.LastLiveAt = timestamp;
        if (persistLog) state.LastLogAt = timestamp;

        return new GpsIngestDecision(true, persistLog, persistLive, persistSession);
    }

    /// <summary>Client có thể gửi giờ lệch; kẹp về quá khứ gần để nhịp ghi không bị vô hiệu.</summary>
    private static DateTime NormalizeTimestamp(DateTime? clientTimestamp, DateTime nowUtc)
    {
        var value = clientTimestamp is { } clientTime ? clientTime.ToUniversalTime() : nowUtc;
        if (value > nowUtc)
        {
            return nowUtc;
        }

        var earliest = nowUtc.AddHours(-24);
        return value < earliest ? earliest : value;
    }

    private static string StateKey(long bookingId) => $"gps_ingest:{bookingId}";

    private static double HaversineMeters(double latitude1, double longitude1, double latitude2, double longitude2)
    {
        const double earthRadiusMeters = 6371000.0;
        var dLat = (latitude2 - latitude1) * Math.PI / 180.0;
        var dLon = (longitude2 - longitude1) * Math.PI / 180.0;
        var a = Math.Pow(Math.Sin(dLat / 2), 2)
            + Math.Cos(latitude1 * Math.PI / 180.0) * Math.Cos(latitude2 * Math.PI / 180.0) * Math.Pow(Math.Sin(dLon / 2), 2);
        return 2 * earthRadiusMeters * Math.Asin(Math.Min(1, Math.Sqrt(a)));
    }

    private sealed class IngestState
    {
        public DateTime? LastAcceptedAt;
        public double LastLatitude;
        public double LastLongitude;
        public double? LastAccuracyMeters;
        public DateTime? LastLogAt;
        public DateTime? LastLiveAt;
        public DateTime? LastSessionAt;
        public DateTime? StationarySince;
        public double ParkedLatitude;
        public double ParkedLongitude;
    }
}
