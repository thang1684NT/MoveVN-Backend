using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using MoveVN.Application.Common.Models;
using MoveVN.Application.Modules.GpsTracking.DTOs;
using MoveVN.Application.Modules.GpsTracking.Interfaces;

namespace MoveVN.Api.Controllers;

/// <summary>
/// API theo dõi GPS chuyến đi. Khách thuê gửi điểm; khách thuê và chủ xe đều xem được.
/// </summary>
[Authorize]
[Route("api/tracking")]
public class TrackingController : BaseApiController
{
    private readonly IGpsTrackingService _gpsTrackingService;

    public TrackingController(IGpsTrackingService gpsTrackingService)
    {
        _gpsTrackingService = gpsTrackingService;
    }

    /// <summary>Khách thuê gửi một lô điểm GPS (gom batch 15–30s/lần để tiết kiệm pin).</summary>
    [HttpPost("{bookingId}/location")]
    public async Task<ActionResult<ApiResponse<GpsPointsAcceptedResponse>>> AddPoints(long bookingId, CreateGpsPointsRequest request, CancellationToken cancellationToken = default)
        => Success(await _gpsTrackingService.AddPointsAsync(bookingId, request, cancellationToken));

    /// <summary>Vị trí hiện tại hoặc vị trí cuối cùng biết được (live | stale | ended | none).</summary>
    [HttpGet("{bookingId}/live")]
    public async Task<ActionResult<ApiResponse<GpsLivePositionResponse>>> GetLivePosition(long bookingId, CancellationToken cancellationToken = default)
        => Success(await _gpsTrackingService.GetLivePositionAsync(bookingId, cancellationToken));

    /// <summary>Lộ trình chi tiết để vẽ polyline playback.</summary>
    [HttpGet("{bookingId}/route")]
    public async Task<ActionResult<ApiResponse<List<GpsRoutePointResponse>>>> GetRoute(
        long bookingId,
        [FromQuery] DateTime? from,
        [FromQuery] DateTime? to,
        CancellationToken cancellationToken = default)
        => Success(await _gpsTrackingService.GetRouteAsync(bookingId, from, to, cancellationToken));

    /// <summary>Địa chỉ chi tiết tại một tọa độ của chuyến (Goong reverse geocode).</summary>
    [HttpGet("{bookingId}/address")]
    public async Task<ActionResult<ApiResponse<string>>> GetAddress(
        long bookingId,
        [FromQuery] double lat,
        [FromQuery] double lng,
        CancellationToken cancellationToken = default)
        => Success(await _gpsTrackingService.GetAddressAsync(bookingId, lat, lng, cancellationToken));

    /// <summary>Polyline phát lại chuyến theo đúng đường phố (OSRM map matching).</summary>
    [HttpGet("{bookingId}/route/road")]
    public async Task<ActionResult<ApiResponse<GpsRoadPathResponse>>> GetRoadPath(long bookingId, CancellationToken cancellationToken = default)
        => Success(await _gpsTrackingService.GetRoadPathAsync(bookingId, cancellationToken));

    /// <summary>Tổng hợp chuyến đi: quãng đường, tốc độ max/TB, số lần mất tín hiệu.</summary>
    [HttpGet("{bookingId}/summary")]
    public async Task<ActionResult<ApiResponse<GpsTripSummaryResponse>>> GetSummary(long bookingId, CancellationToken cancellationToken = default)
        => Success(await _gpsTrackingService.GetSummaryAsync(bookingId, cancellationToken));

    [HttpGet("{bookingId}/session")]
    public async Task<ActionResult<ApiResponse<GpsTrackingSessionResponse>>> GetSession(long bookingId, CancellationToken cancellationToken = default)
        => Success(await _gpsTrackingService.GetSessionAsync(bookingId, cancellationToken));

    /// <summary>Chủ xe yêu cầu khách thuê bật lại GPS (gửi thông báo — không thể bật hộ).</summary>
    [HttpPost("{bookingId}/request-gps")]
    public async Task<ActionResult<ApiResponse<RequestGpsEnableResponse>>> RequestGpsEnable(long bookingId, CancellationToken cancellationToken = default)
        => Success(await _gpsTrackingService.RequestGpsEnableAsync(bookingId, cancellationToken));

    /// <summary>Khách thuê bật/tắt chia sẻ vị trí cho chuyến (lưu lựa chọn phía máy chủ).</summary>
    [HttpPost("{bookingId}/consent")]
    public async Task<ActionResult<ApiResponse<GpsSharingConsentResponse>>> SetSharingConsent(long bookingId, GpsSharingConsentRequest request, CancellationToken cancellationToken = default)
        => Success(await _gpsTrackingService.SetSharingConsentAsync(bookingId, request, cancellationToken));

    /// <summary>Bản đồ tổng hợp của chủ xe: các xe đang cho thuê kèm vị trí mới nhất.</summary>
    [HttpGet("owner/vehicles")]
    [Authorize(Roles = "Owner")]
    public async Task<ActionResult<ApiResponse<OwnerTrackingOverviewResponse>>> GetOwnerActiveVehicles(CancellationToken cancellationToken = default)
        => Success(await _gpsTrackingService.GetOwnerActiveVehiclesAsync(cancellationToken));
}
