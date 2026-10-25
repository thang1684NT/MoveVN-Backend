namespace MoveVN.Domain.Entities;

/// <summary>
/// Phiên theo dõi GPS của một booking. Tạo lười (lazy) khi khách thuê gửi điểm
/// GPS đầu tiên — hành động gửi vị trí chính là sự đồng ý chia sẻ vị trí.
/// Kết thúc khi booking rời trạng thái đang thuê (do background service xử lý).
/// </summary>
public class TrackingSession
{
    public long Id { get; set; }
    public long BookingId { get; set; }
    public long CustomerId { get; set; }
    public long OwnerId { get; set; }
    public long VehicleId { get; set; }

    /// <summary>Khách thuê đã đồng ý chia sẻ vị trí (tự động khi gửi điểm đầu tiên).</summary>
    public bool ConsentGiven { get; set; }
    public DateTime? ConsentAt { get; set; }

    public DateTime StartedAt { get; set; } = DateTime.UtcNow;
    public DateTime? EndedAt { get; set; }

    /// <summary>bookingEnded | completed | cancelled | ...</summary>
    public string? EndReason { get; set; }

    /// <summary>Active | Stale | Ended.</summary>
    public string State { get; set; } = "Active";

    /// <summary>Lần cuối nhận được điểm GPS (so sánh với now - StaleAfter để phát hiện mất tín hiệu).</summary>
    public DateTime? LastSeenAt { get; set; }
    public decimal? LastLatitude { get; set; }
    public decimal? LastLongitude { get; set; }

    /// <summary>Số lần mất tín hiệu trong phiên.</summary>
    public int SignalLostCount { get; set; }

    public DateTime CreatedAt { get; set; } = DateTime.UtcNow;
    public DateTime? UpdatedAt { get; set; }
}
