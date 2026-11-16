using MoveVN.Domain.Entities;
using MoveVN.Application.Modules.GpsTracking.DTOs;

namespace MoveVN.Application.Modules.GpsTracking.Interfaces;

public interface IGpsTrackingService
{
    /// <summary>Khách thuê gửi một lô điểm GPS trong chuyến đang diễn ra.</summary>
    Task<GpsPointsAcceptedResponse> AddPointsAsync(long bookingId, CreateGpsPointsRequest request, CancellationToken cancellationToken = default);

    /// <summary>Vị trí hiện tại (Redis) hoặc vị trí cuối cùng biết được (session).</summary>
    Task<GpsLivePositionResponse> GetLivePositionAsync(long bookingId, CancellationToken cancellationToken = default);

    /// <summary>Lộ trình chi tiết từ log MongoDB để vẽ polyline.</summary>
    Task<List<GpsRoutePointResponse>> GetRouteAsync(long bookingId, DateTime? from, DateTime? to, CancellationToken cancellationToken = default);

    /// <summary>Tọa độ → địa chỉ chi tiết (Goong reverse geocode, cache 10 phút theo lưới ~11m).</summary>
    Task<string?> GetAddressAsync(long bookingId, double latitude, double longitude, CancellationToken cancellationToken = default);

    /// <summary>Polyline phát lại chuyến đi theo đúng đường phố (OSRM map matching, fallback nối thẳng).</summary>
    Task<GpsRoadPathResponse> GetRoadPathAsync(long bookingId, CancellationToken cancellationToken = default);

    /// <summary>Tổng hợp chuyến đi: đọc TripSummaries nếu có, không thì tính tạm từ log Mongo.</summary>
    Task<GpsTripSummaryResponse> GetSummaryAsync(long bookingId, CancellationToken cancellationToken = default);

    Task<GpsTrackingSessionResponse> GetSessionAsync(long bookingId, CancellationToken cancellationToken = default);

    /// <summary>Chủ xe yêu cầu khách bật lại GPS (gửi thông báo, không thể bật hộ).</summary>
    Task<RequestGpsEnableResponse> RequestGpsEnableAsync(long bookingId, CancellationToken cancellationToken = default);

    /// <summary>Khách thuê chủ động bật/tắt chia sẻ vị trí cho chuyến đang thuê.</summary>
    Task<GpsSharingConsentResponse> SetSharingConsentAsync(long bookingId, GpsSharingConsentRequest request, CancellationToken cancellationToken = default);

    /// <summary>Bản đồ tổng hợp: các xe đang cho thuê của chủ xe kèm vị trí mới nhất (một lần gọi).</summary>
    Task<OwnerTrackingOverviewResponse> GetOwnerActiveVehiclesAsync(CancellationToken cancellationToken = default);

    /// <summary>Quét các phiên đang mở: kết thúc phiên của booking đã xong, đánh dấu mất tín hiệu. Chạy định kỳ từ background service.</summary>
    Task CheckSessionsAsync(CancellationToken cancellationToken = default);

    /// <summary>Kiểm tra caller là khách thuê hoặc chủ xe của booking; ném AppException nếu không phải. Dùng cho TrackingHub.</summary>
    Task<Booking> GetAccessibleBookingAsync(long bookingId, CancellationToken cancellationToken = default);
}
