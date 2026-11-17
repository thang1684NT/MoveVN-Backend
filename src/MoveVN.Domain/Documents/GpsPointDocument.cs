using MongoDB.Bson.Serialization.Attributes;

namespace MoveVN.Domain.Documents;

/// <summary>
/// Một điểm GPS trong lộ trình chuyến đi, lưu trong MongoDB time-series collection
/// "gps_points" (timeField = Timestamp, metaField = Meta, TTL cấu hình — mặc định 60 ngày).
/// Collection time-series tự sinh _id phía server nên document không khai báo Id.
/// [BsonIgnoreExtraElements]: sau khi delete point trong time-series, MongoDB materialize
/// bucket cũ và bản ghi đọc ra có thêm _id — không ignore sẽ ném FormatException khi find.
/// </summary>
[BsonIgnoreExtraElements]
public class GpsPointDocument
{
    public DateTime Timestamp { get; set; } = DateTime.UtcNow;
    public GpsPointMeta Meta { get; set; } = new();
    public double Latitude { get; set; }
    public double Longitude { get; set; }

    /// <summary>Tốc độ km/h do điện thoại báo cáo.</summary>
    public double? SpeedKmh { get; set; }

    /// <summary>Độ chính xác của điểm đo (mét).</summary>
    public double? AccuracyMeters { get; set; }
    public double? Heading { get; set; }

    /// <summary>Android phát hiện thiết bị đang giả lập vị trí (mock location).</summary>
    public bool IsMock { get; set; }

    /// <summary>ok | gps_off | no_network (do app khách tự báo cáo nguyên nhân).</summary>
    public string Status { get; set; } = "ok";
}

public class GpsPointMeta
{
    public long BookingId { get; set; }
    public long VehicleId { get; set; }
    public long CustomerId { get; set; }
}
