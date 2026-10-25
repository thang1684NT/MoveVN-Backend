namespace MoveVN.Domain.Entities;

/// <summary>
/// Kết quả tổng hợp của một chuyến đi, tính từ log MongoDB khi phiên tracking kết thúc.
/// Log điểm chi tiết (gps_points) bị TTL xóa sau 90 ngày, tổng hợp này giữ lâu hơn
/// để phục vụ báo cáo và khiếu nại.
/// </summary>
public class TripSummary
{
    public long Id { get; set; }
    public long BookingId { get; set; }
    public decimal DistanceKm { get; set; }
    public decimal MaxSpeedKmh { get; set; }
    public decimal AvgSpeedKmh { get; set; }
    public int PointCount { get; set; }
    public int SignalLostCount { get; set; }
    public DateTime? StartedAt { get; set; }
    public DateTime? EndedAt { get; set; }
    public DateTime CreatedAt { get; set; } = DateTime.UtcNow;
}
