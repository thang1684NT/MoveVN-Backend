using MoveVN.Application.Modules.GpsTracking.DTOs;

namespace MoveVN.Application.Modules.GpsTracking.Interfaces;

/// <summary>
/// Quyết định điểm GPS nào đáng ghi xuống từng tầng lưu trữ. Điện thoại gửi điểm
/// mỗi ~8s nhưng chuyến dài ngày không được phép sinh hàng chục nghìn document:
/// policy lọc nhiễu, giãn nhịp ghi và tạm dừng ghi log khi xe đỗ lâu.
/// </summary>
public interface IGpsIngestPolicy
{
    /// <summary>
    /// Chấm từng điểm trong batch (theo thứ tự gửi lên). Kết quả cùng chỉ số với
    /// <paramref name="points"/>; Accepted=false nghĩa là điểm bị coi là nhiễu.
    /// State giữ theo booking nên phải gọi tuần tự cho cùng một booking.
    /// </summary>
    IReadOnlyList<GpsIngestDecision> Evaluate(long bookingId, IReadOnlyList<GpsPointRequest> points, DateTime nowUtc);
}

/// <param name="Accepted">Điểm đủ tin cậy để dùng cho realtime (SignalR) và session.</param>
/// <param name="PersistLog">Đến lượt ghi Mongo (đã giãn nhịp / đang đỗ thì chỉ ghi anchor).</param>
/// <param name="PersistLivePosition">Đến lượt cập nhật vị trí sống trên Redis.</param>
/// <param name="PersistSession">Đến lượt cập nhật tracking_sessions trên Postgres.</param>
public readonly record struct GpsIngestDecision(
    bool Accepted,
    bool PersistLog,
    bool PersistLivePosition,
    bool PersistSession);
