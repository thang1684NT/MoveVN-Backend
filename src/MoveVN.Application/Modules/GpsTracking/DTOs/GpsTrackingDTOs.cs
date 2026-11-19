namespace MoveVN.Application.Modules.GpsTracking.DTOs;

public class GpsPointRequest
{
    public double Latitude { get; set; }
    public double Longitude { get; set; }
    public double? SpeedKmh { get; set; }
    public double? AccuracyMeters { get; set; }
    public double? Heading { get; set; }
    public bool IsMock { get; set; }

    /// <summary>ok | gps_off | no_network — app khách tự báo cáo trạng thái thiết bị.</summary>
    public string Status { get; set; } = "ok";
    public DateTime? ClientTimestamp { get; set; }
}

public class CreateGpsPointsRequest
{
    public List<GpsPointRequest> Points { get; set; } = [];
}

public class GpsPointsAcceptedResponse
{
    public long BookingId { get; set; }
    public long SessionId { get; set; }
    public int AcceptedCount { get; set; }
    public bool TrackingActive { get; set; }
}

/// <summary>Vị trí hiện tại của xe: state = live | stale | ended | none.</summary>
public class GpsLivePositionResponse
{
    public long BookingId { get; set; }
    public string State { get; set; } = "none";
    /// <summary>Trạng thái chia sẻ: sharing | paused | declined | notShared | ended.</summary>
    public string SharingState { get; set; } = "notShared";
    public double? Latitude { get; set; }
    public double? Longitude { get; set; }
    public double? SpeedKmh { get; set; }
    public double? Heading { get; set; }
    public bool IsMock { get; set; }
    public string Status { get; set; } = "ok";
    public DateTime? LastUpdatedAt { get; set; }
    public bool TrackingActive { get; set; }
}

public class GpsRoutePointResponse
{
    public DateTime Timestamp { get; set; }
    public double Latitude { get; set; }
    public double Longitude { get; set; }
    public double? SpeedKmh { get; set; }
    public string Status { get; set; } = "ok";
}

public class GpsLatLngPoint
{
    public double Latitude { get; set; }
    public double Longitude { get; set; }
}

/// <summary>
/// Một đoạn liền mạch của lộ trình. Gps gap (mất tín hiệu, nhảy xa, status lỗi) tách thành
/// đoạn mới — client không được nối hai đoạn liền kề bằng đường thẳng.
/// </summary>
public class GpsPathSegment
{
    /// <summary>true nếu đoạn này có dùng geometry bám phố từ map matcher.</summary>
    public bool Matched { get; set; }
    public List<GpsLatLngPoint> Points { get; set; } = [];
}

/// <summary>Polyline lộ trình để phát lại chuyến đi. Matched=true nghĩa là đã map matching theo đường phố (OSRM).</summary>
public class GpsRoadPathResponse
{
    public long BookingId { get; set; }
    public bool Matched { get; set; }

    /// <summary>Toàn bộ điểm nối liền (tương thích client cũ); client mới dùng Segments.</summary>
    public List<GpsLatLngPoint> Path { get; set; } = [];

    /// <summary>Các đoạn liền mạch; giữa hai đoạn là gap, không vẽ/không tính quãng đường.</summary>
    public List<GpsPathSegment> Segments { get; set; } = [];
}

public class GpsTripSummaryResponse
{
    public long BookingId { get; set; }
    public decimal DistanceKm { get; set; }
    public decimal MaxSpeedKmh { get; set; }
    public decimal AvgSpeedKmh { get; set; }
    public int PointCount { get; set; }
    public int SignalLostCount { get; set; }
    public DateTime? StartedAt { get; set; }
    public DateTime? EndedAt { get; set; }

    /// <summary>true: đọc từ bảng TripSummaries; false: tính tạm từ log Mongo (chuyến chưa kết thúc).</summary>
    public bool Persisted { get; set; }
}

public class GpsTrackingSessionResponse
{
    public long Id { get; set; }
    public long BookingId { get; set; }
    public long VehicleId { get; set; }
    public bool ConsentGiven { get; set; }
    public DateTime StartedAt { get; set; }
    public DateTime? EndedAt { get; set; }
    public string? EndReason { get; set; }
    public string State { get; set; } = "Active";
    /// <summary>sharing | paused | declined | notShared | ended</summary>
    public string SharingState { get; set; } = "notShared";
    public DateTime? LastSeenAt { get; set; }
    public int SignalLostCount { get; set; }
    public bool TrackingActive { get; set; }
}

public class RequestGpsEnableResponse
{
    public long BookingId { get; set; }
    public bool Requested { get; set; }
    public DateTime RequestedAt { get; set; } = DateTime.UtcNow;
}

/// <summary>Khách thuê chủ động bật/tắt chia sẻ vị trí cho chuyến đang thuê.</summary>
public class GpsSharingConsentRequest
{
    public bool Granted { get; set; }
}

public class GpsSharingConsentResponse
{
    public long BookingId { get; set; }
    public bool ConsentGiven { get; set; }
    public string SharingState { get; set; } = "notShared";
    public DateTime UpdatedAt { get; set; } = DateTime.UtcNow;
}

/// <summary>Một xe đang cho thuê trong bản đồ tổng hợp của chủ xe.</summary>
public class OwnerTrackingVehicleResponse
{
    public long BookingId { get; set; }
    public string BookingCode { get; set; } = string.Empty;
    public long VehicleId { get; set; }
    public string? LicensePlate { get; set; }
    public string BookingStatus { get; set; } = string.Empty;
    public string SharingState { get; set; } = "notShared";
    public string State { get; set; } = "none";
    public double? Latitude { get; set; }
    public double? Longitude { get; set; }
    public double? SpeedKmh { get; set; }
    public double? Heading { get; set; }
    public bool IsMock { get; set; }
    public DateTime? LastUpdatedAt { get; set; }
    public bool TrackingActive { get; set; }
}

public class OwnerTrackingOverviewResponse
{
    public List<OwnerTrackingVehicleResponse> Items { get; set; } = [];
    public DateTime ServerTimestamp { get; set; } = DateTime.UtcNow;
}

/// <summary>Payload đẩy realtime qua TrackingHub cho chủ xe khi có điểm GPS mới.</summary>
public class GpsLocationUpdatedPayload
{
    public long BookingId { get; set; }
    public double Latitude { get; set; }
    public double Longitude { get; set; }
    public double? SpeedKmh { get; set; }
    public double? AccuracyMeters { get; set; }
    public double? Heading { get; set; }
    public bool IsMock { get; set; }
    public string Status { get; set; } = "ok";
    public DateTime ServerTimestamp { get; set; } = DateTime.UtcNow;
}

/// <summary>
/// Payload đẩy realtime khi trạng thái tracking đổi:
/// lost (mất tín hiệu) | restored (có lại GPS) | ended (chuyến kết thúc) |
/// gpsEnableRequested | sharingStarted | sharingStopped.
/// </summary>
public class GpsStatusChangedPayload
{
    public long BookingId { get; set; }
    public string Status { get; set; } = string.Empty;
    public DateTime ServerTimestamp { get; set; } = DateTime.UtcNow;
}
