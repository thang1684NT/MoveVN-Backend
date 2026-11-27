using System.Text.Json;
using Microsoft.Extensions.Caching.Memory;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.Logging;
using MoveVN.Application.Common.Errors;
using MoveVN.Application.Common.Exceptions;
using MoveVN.Application.Modules.Auth.Interfaces;
using MoveVN.Application.Modules.Bookings.Interfaces;
using MoveVN.Application.Modules.GpsTracking.DTOs;
using MoveVN.Application.Modules.GpsTracking.Interfaces;
using MoveVN.Application.Modules.Locations.Interfaces;
using MoveVN.Application.Modules.Notifications.DTOs;
using MoveVN.Application.Modules.Notifications.Interfaces;
using MoveVN.Application.Modules.SystemConfigs.DTOs;
using MoveVN.Application.Modules.SystemConfigs.Interfaces;
using MoveVN.Domain.Documents;
using MoveVN.Domain.Entities;

namespace MoveVN.Application.Modules.GpsTracking.Services;

public class GpsTrackingService : IGpsTrackingService
{
    /// <summary>Booking đang thuê mới được track (khớp cách xác định "ongoing" của BookingService).</summary>
    private static readonly string[] ActiveBookingStatuses = ["InProgress", "Returning"];
    private static readonly string[] ValidPointStatuses = ["ok", "gps_off", "no_network"];

    /// <summary>Geometry map matching dài hơn quỹ đạo GPS quá 35% ⇒ matcher dựng đường vòng, không dùng.</summary>
    private const double MaxGeometryDetourRatio = 1.35;

    /// <summary>Hai đỉnh liền kề cách &gt; 250 m = geometry đứt leg; nối thẳng sẽ thành đường cắt ngang.</summary>
    private const double MaxGeometryJumpMeters = 250;

    /// <summary>
    /// Geometry lệch khỏi vệt GPS quá ngưỡng này là matcher tự dựng đường khác (đi–về thành vòng).
    /// Đây là mức sàn; ngưỡng thực tế nới theo sai số GPS (2 × trung vị accuracy).
    /// </summary>
    private const double MaxGeometryOffsetMeters = 40;

    /// <summary>
    /// Giữa hai mốc GPS liền kề, đường bám phố không được dài quá ngưỡng này so với khoảng cách thẳng.
    /// Vượt ngưỡng = matcher dựng vòng (đi–về song song) → nối thẳng cho đúng thực tế.
    /// </summary>
    private const double MaxHopDetourRatio = 1.6;

    /// <summary>Hai điểm log cách nhau quá ngưỡng này = mất tín hiệu, tách đoạn (không nối bằng đường thẳng).</summary>
    private const int DefaultMatchGapSeconds = 120;

    /// <summary>
    /// Gap thời gian chỉ tách đoạn khi xe đã rời chỗ quá ngưỡng này. Heartbeat lúc đỗ
    /// (300s, lệch vài mét) không phải mất tín hiệu; chẻ ra sẽ khiến mỗi mẩu match riêng
    /// và lệch đường, tuyến phát lại bị vụn. Chặng ngắn sau mất sóng (vào hầm ~100 m)
    /// vẫn phải giữ chung đoạn để matcher vẽ đúng khúc đường đã đi.
    /// </summary>
    private const double MinGapMoveMeters = 200;

    /// <summary>
    /// Cụm điểm quanh quẩn trong bán kính này đủ lâu là đang đỗ / mất sóng (vào hầm, bãi ngầm),
    /// không phải di chuyển. Matcher nếu thấy từng điểm sẽ snap mỗi điểm sang một nhánh phố
    /// khác nhau quanh ngã tư rồi nối thành vòng tam giác — phải gộp cụm về một mốc trước khi match.
    /// </summary>
    private const double StationaryClusterRadiusMeters = 60;

    private const double StationaryClusterMinSeconds = 60;

    /// <summary>Nhảy xa hơn quãng đường xe chạy hợp lý trong khoảng thời gian đó ⇒ đứt đoạn.</summary>
    private const double MaxSegmentSpeedMetersPerSecond = 120.0 / 3.6;

    /// <summary>Đoạn playback dài hơn quãng đường GPS cho phép trong thời gian thực ⇒ geometry ảo, bỏ.</summary>
    private const double MaxPlaybackSpeedKmh = 150;

    // State của TrackingSession dùng thêm 2 giá trị (không đổi schema):
    // Paused = khách đã từng chia sẻ rồi dừng; Declined = khách từ chối trước khi chia sẻ.
    private const string SessionStatePaused = "Paused";
    private const string SessionStateDeclined = "Declined";

    // Trạng thái chia sẻ trả cho client: sharing | paused | declined | notShared | ended.
    private const string SharingStateSharing = "sharing";
    private const string SharingStatePaused = "paused";
    private const string SharingStateDeclined = "declined";
    private const string SharingStateNotShared = "notShared";
    private const string SharingStateEnded = "ended";

    private readonly ICurrentUserContext _currentUserContext;
    private readonly IBookingRepository _bookingRepository;
    private readonly ITrackingSessionRepository _trackingSessionRepository;
    private readonly IGpsLivePositionStore _gpsLivePositionStore;
    private readonly IGpsPointLogService _gpsPointLogService;
    private readonly IGpsIngestPolicy _gpsIngestPolicy;
    private readonly IGpsRealtimeDispatcher _gpsRealtimeDispatcher;
    private readonly INotificationService _notificationService;
    private readonly IGoongPlaceService _goongPlaceService;
    private readonly IOsrmMapMatcher _osrmMapMatcher;
    private readonly IMemoryCache _memoryCache;
    private readonly IConfiguration _configuration;
    private readonly ISystemConfigService _systemConfigService;
    private readonly ILogger<GpsTrackingService> _logger;

    public GpsTrackingService(
        ICurrentUserContext currentUserContext,
        IBookingRepository bookingRepository,
        ITrackingSessionRepository trackingSessionRepository,
        IGpsLivePositionStore gpsLivePositionStore,
        IGpsPointLogService gpsPointLogService,
        IGpsIngestPolicy gpsIngestPolicy,
        IGpsRealtimeDispatcher gpsRealtimeDispatcher,
        INotificationService notificationService,
        IGoongPlaceService goongPlaceService,
        IOsrmMapMatcher osrmMapMatcher,
        IMemoryCache memoryCache,
        IConfiguration configuration,
        ISystemConfigService systemConfigService,
        ILogger<GpsTrackingService> logger)
    {
        _currentUserContext = currentUserContext;
        _bookingRepository = bookingRepository;
        _trackingSessionRepository = trackingSessionRepository;
        _gpsLivePositionStore = gpsLivePositionStore;
        _gpsPointLogService = gpsPointLogService;
        _gpsIngestPolicy = gpsIngestPolicy;
        _gpsRealtimeDispatcher = gpsRealtimeDispatcher;
        _notificationService = notificationService;
        _goongPlaceService = goongPlaceService;
        _osrmMapMatcher = osrmMapMatcher;
        _memoryCache = memoryCache;
        _configuration = configuration;
        _systemConfigService = systemConfigService;
        _logger = logger;
    }

    /// <summary>Cờ admin bật/tắt toàn bộ chức năng chia sẻ vị trí (mặc định tắt).</summary>
    private Task<bool> IsGpsTrackingEnabledAsync(CancellationToken cancellationToken)
        => _systemConfigService.GetBoolAsync(SystemConfigKeys.GpsTrackingEnabled, false, cancellationToken);

    public async Task<GpsPointsAcceptedResponse> AddPointsAsync(long bookingId, CreateGpsPointsRequest request, CancellationToken cancellationToken = default)
    {
        var userId = _currentUserContext.UserId ?? throw new AppException(ErrorCode.UNAUTHORIZED);
        if (!await IsGpsTrackingEnabledAsync(cancellationToken))
        {
            throw new AppException(ErrorCode.GPS_FEATURE_DISABLED);
        }
        if (request.Points is not { Count: > 0 })
        {
            throw new AppException(ErrorCode.GPS_POINTS_INVALID, ["Danh sách điểm vị trí không được để trống."]);
        }

        var maxPoints = GetConfigInt("GpsTracking:MaxPointsPerRequest", 50);
        if (request.Points.Count > maxPoints)
        {
            throw new AppException(ErrorCode.GPS_TOO_MANY_POINTS);
        }

        var invalid = new List<int>();
        for (var index = 0; index < request.Points.Count; index++)
        {
            if (!IsValidCoordinate(request.Points[index].Latitude, request.Points[index].Longitude))
            {
                invalid.Add(index + 1);
            }
        }
        if (invalid.Count > 0)
        {
            throw new AppException(ErrorCode.GPS_POINTS_INVALID, [$"Điểm vị trí thứ {string.Join(", ", invalid)} có tọa độ không hợp lệ."]);
        }

        // Chỉ khách thuê (người cầm điện thoại) gửi vị trí; chủ xe chỉ xem.
        var booking = await GetAccessibleBookingAsync(bookingId, cancellationToken);
        if (booking.CustomerId != userId)
        {
            throw new AppException(ErrorCode.BOOKING_NOT_OWNER);
        }
        if (!IsActiveBooking(booking))
        {
            throw new AppException(ErrorCode.GPS_BOOKING_NOT_ACTIVE);
        }

        var now = DateTime.UtcNow;
        var session = await _trackingSessionRepository.GetByBookingIdAsync(bookingId, cancellationToken);
        // Khách đã chủ động tắt chia sẻ (hoặc từ chối) → không nhận điểm, tránh việc
        // client cũ/auto-resume vô tình bật lại khi chưa có sự đồng ý.
        if (session is not null && (!session.ConsentGiven || session.State is SessionStatePaused or SessionStateDeclined))
        {
            throw new AppException(ErrorCode.GPS_SHARING_DISABLED);
        }

        // Lọc nhiễu + giãn nhịp ghi: điện thoại gửi mỗi ~8s nhưng Mongo/Redis/Postgres
        // chỉ cần ghi thưa hơn rất nhiều (xem GpsIngestPolicy).
        var decisions = _gpsIngestPolicy.Evaluate(booking.Id, request.Points, now);
        var acceptedPoints = new List<GpsPointRequest>(request.Points.Count);
        var logPoints = new List<GpsPointRequest>();
        GpsPointRequest? livePoint = null;
        GpsPointRequest? sessionPoint = null;
        for (var index = 0; index < request.Points.Count; index++)
        {
            var decision = decisions[index];
            if (!decision.Accepted)
            {
                continue;
            }

            var point = request.Points[index];
            if (decision.Latitude is { } pinnedLat && decision.Longitude is { } pinnedLng)
            {
                // Đang đỗ: dùng toạ độ mốc thay cho toạ độ nhiễu của điện thoại.
                point = new GpsPointRequest
                {
                    Latitude = pinnedLat,
                    Longitude = pinnedLng,
                    SpeedKmh = decision.SpeedKmh ?? point.SpeedKmh,
                    AccuracyMeters = point.AccuracyMeters,
                    Heading = point.Heading,
                    IsMock = point.IsMock,
                    Status = point.Status,
                    ClientTimestamp = point.ClientTimestamp,
                };
            }

            acceptedPoints.Add(point);
            if (decision.PersistLog) logPoints.Add(point);
            if (decision.PersistLivePosition) livePoint = point;
            if (decision.PersistSession) sessionPoint = point;
        }

        if (acceptedPoints.Count == 0)
        {
            // Cả batch là nhiễu: vẫn trả 200 để app không retry, nhưng không ghi gì.
            return new GpsPointsAcceptedResponse
            {
                BookingId = booking.Id,
                SessionId = session?.Id ?? 0,
                AcceptedCount = request.Points.Count,
                TrackingActive = true,
            };
        }

        var restored = false;
        var isNewSession = false;
        var sessionTouched = false;
        if (session is null)
        {
            // Gửi điểm đầu tiên = khách đồng ý chia sẻ vị trí cho chuyến này.
            session = new TrackingSession
            {
                BookingId = booking.Id,
                CustomerId = booking.CustomerId,
                OwnerId = booking.OwnerId,
                VehicleId = booking.VehicleId,
                ConsentGiven = true,
                ConsentAt = now,
                StartedAt = now,
                State = "Active",
            };
            isNewSession = true;
            sessionTouched = true;
            await _trackingSessionRepository.AddAsync(session, cancellationToken);
        }
        else if (session.State == "Stale")
        {
            session.State = "Active";
            restored = true;
            sessionTouched = true;
        }

        var last = acceptedPoints[^1];
        if (sessionPoint is not null)
        {
            session.LastSeenAt = now;
            session.LastLatitude = (decimal)sessionPoint.Latitude;
            session.LastLongitude = (decimal)sessionPoint.Longitude;
            sessionTouched = true;
        }
        // Session vừa AddAsync đã nằm trong ChangeTracker (state Added) nên KHÔNG được
        // gọi Update — Id vẫn là giá trị tạm và EF sẽ từ chối đổi sang Modified.
        if (sessionTouched)
        {
            if (!isNewSession)
            {
                _trackingSessionRepository.Update(session);
            }
            await _trackingSessionRepository.SaveChangesAsync(cancellationToken);
        }

        // Vị trí sống: Redis TTL tự hết hạn → chủ xe thấy "mất tín hiệu" mà không cần quét.
        var liveTtl = TimeSpan.FromSeconds(Math.Max(60, GetConfigInt("GpsTracking:LiveTtlSeconds", 120)));
        if (livePoint is not null)
        {
            await _gpsLivePositionStore.SetAsync(new GpsLivePosition(
                booking.Id, livePoint.Latitude, livePoint.Longitude, livePoint.SpeedKmh, livePoint.Heading, livePoint.IsMock,
                NormalizeStatus(livePoint.Status), now), liveTtl, cancellationToken);
        }

        // Log thô xuống MongoDB — lỗi log không được chặn luồng realtime.
        if (logPoints.Count > 0)
        {
            try
            {
                var documents = logPoints.Select(point => new GpsPointDocument
                {
                    Timestamp = point.ClientTimestamp is { } clientTime ? clientTime.ToUniversalTime() : now,
                    Meta = new GpsPointMeta { BookingId = booking.Id, VehicleId = booking.VehicleId, CustomerId = booking.CustomerId },
                    Latitude = point.Latitude,
                    Longitude = point.Longitude,
                    SpeedKmh = point.SpeedKmh,
                    AccuracyMeters = point.AccuracyMeters,
                    Heading = point.Heading,
                    IsMock = point.IsMock,
                    Status = NormalizeStatus(point.Status),
                }).ToList();
                await _gpsPointLogService.AddPointsAsync(documents, cancellationToken);
            }
            catch (Exception exception)
            {
                _logger.LogWarning(exception, "Failed to persist GPS points for booking {BookingId}; realtime tracking continues.", bookingId);
            }
        }

        var payload = new GpsLocationUpdatedPayload
        {
            BookingId = booking.Id,
            Latitude = last.Latitude,
            Longitude = last.Longitude,
            SpeedKmh = last.SpeedKmh,
            AccuracyMeters = last.AccuracyMeters,
            Heading = last.Heading,
            IsMock = last.IsMock,
            Status = NormalizeStatus(last.Status),
            ServerTimestamp = now,
        };
        await _gpsRealtimeDispatcher.SendLocationUpdatedAsync(payload, cancellationToken);

        if (restored)
        {
            await PushStatusChangedAsync(booking, session, "restored",
                "GPS đã kết nối lại",
                $"{booking.BookingCode}: Khách thuê đã bật lại chia sẻ vị trí.",
                $"gps:restored:{booking.Id}:{now:yyyyMMddHHmmss}", cancellationToken);
        }

        return new GpsPointsAcceptedResponse
        {
            BookingId = booking.Id,
            SessionId = session.Id,
            AcceptedCount = request.Points.Count,
            TrackingActive = true,
        };
    }

    public async Task<GpsLivePositionResponse> GetLivePositionAsync(long bookingId, CancellationToken cancellationToken = default)
    {
        var booking = await GetAccessibleBookingAsync(bookingId, cancellationToken);
        if (!await IsGpsTrackingEnabledAsync(cancellationToken))
        {
            return new GpsLivePositionResponse
            {
                BookingId = booking.Id,
                TrackingActive = false,
                SharingState = SharingStateNotShared,
                State = "none",
            };
        }
        var session = await _trackingSessionRepository.GetByBookingIdAsync(bookingId, cancellationToken);
        return await BuildLivePositionAsync(booking, session, cancellationToken);
    }

    public async Task<List<GpsRoutePointResponse>> GetRouteAsync(long bookingId, DateTime? from, DateTime? to, CancellationToken cancellationToken = default)
    {
        await GetAccessibleBookingAsync(bookingId, cancellationToken);
        var limit = GetConfigInt("GpsTracking:RouteLimit", 2000);
        var points = await _gpsPointLogService.GetRouteAsync(bookingId, from, to, limit, cancellationToken);
        return points.Select(point => new GpsRoutePointResponse
        {
            Timestamp = point.Timestamp,
            Latitude = point.Latitude,
            Longitude = point.Longitude,
            SpeedKmh = point.SpeedKmh,
            Status = point.Status,
        }).ToList();
    }

    public async Task<GpsTrackingSessionResponse> GetSessionAsync(long bookingId, CancellationToken cancellationToken = default)
    {
        var booking = await GetAccessibleBookingAsync(bookingId, cancellationToken);
        if (!await IsGpsTrackingEnabledAsync(cancellationToken))
        {
            // Tính năng đang tắt: coi như không có phiên chia sẻ, không tạo lỗi cho client.
            return new GpsTrackingSessionResponse
            {
                Id = 0,
                BookingId = booking.Id,
                VehicleId = booking.VehicleId,
                ConsentGiven = false,
                StartedAt = DateTime.UtcNow,
                State = "Ended",
                SharingState = SharingStateNotShared,
                TrackingActive = false,
            };
        }
        var session = await _trackingSessionRepository.GetByBookingIdAsync(bookingId, cancellationToken)
            ?? throw new AppException(ErrorCode.GPS_TRACKING_NOT_FOUND);
        return new GpsTrackingSessionResponse
        {
            Id = session.Id,
            BookingId = booking.Id,
            VehicleId = session.VehicleId,
            ConsentGiven = session.ConsentGiven,
            StartedAt = session.StartedAt,
            EndedAt = session.EndedAt,
            EndReason = session.EndReason,
            State = session.State,
            SharingState = ResolveSharingState(session),
            LastSeenAt = session.LastSeenAt,
            SignalLostCount = session.SignalLostCount,
            TrackingActive = IsActiveBooking(booking),
        };
    }

    public async Task<RequestGpsEnableResponse> RequestGpsEnableAsync(long bookingId, CancellationToken cancellationToken = default)
    {
        var userId = _currentUserContext.UserId ?? throw new AppException(ErrorCode.UNAUTHORIZED);
        if (!await IsGpsTrackingEnabledAsync(cancellationToken))
        {
            throw new AppException(ErrorCode.GPS_FEATURE_DISABLED);
        }
        var booking = await GetAccessibleBookingAsync(bookingId, cancellationToken);
        if (booking.OwnerId != userId)
        {
            throw new AppException(ErrorCode.BOOKING_NOT_OWNER);
        }
        if (!IsActiveBooking(booking))
        {
            throw new AppException(ErrorCode.GPS_BOOKING_NOT_ACTIVE);
        }

        var now = DateTime.UtcNow;
        await _notificationService.CreateAsync(new CreateNotificationRequest
        {
            UserId = booking.CustomerId,
            Type = "GPS",
            Title = "Yêu cầu bật định vị",
            Body = $"{booking.BookingCode}: Chủ xe yêu cầu bạn bật GPS để theo dõi vị trí trong chuyến đi.",
            DataJson = JsonSerializer.Serialize(new
            {
                bookingId = booking.Id,
                bookingCode = booking.BookingCode,
                action = "EnableGps",
                targetPath = "TripDetail",
            }),
            Channel = "InApp",
            DeduplicationKey = $"gps:enable:{booking.Id}:{now:yyyyMMddHHmm}",
        }, cancellationToken);

        await _gpsRealtimeDispatcher.SendStatusChangedAsync(new GpsStatusChangedPayload
        {
            BookingId = booking.Id,
            Status = "gpsEnableRequested",
            ServerTimestamp = now,
        }, cancellationToken);

        return new RequestGpsEnableResponse { BookingId = booking.Id, Requested = true, RequestedAt = now };
    }

    public async Task<GpsSharingConsentResponse> SetSharingConsentAsync(long bookingId, GpsSharingConsentRequest request, CancellationToken cancellationToken = default)
    {
        var userId = _currentUserContext.UserId ?? throw new AppException(ErrorCode.UNAUTHORIZED);
        if (!await IsGpsTrackingEnabledAsync(cancellationToken))
        {
            throw new AppException(ErrorCode.GPS_FEATURE_DISABLED);
        }
        var booking = await GetAccessibleBookingAsync(bookingId, cancellationToken);
        // Chỉ khách thuê (người cầm thiết bị) mới quyết định chia sẻ vị trí.
        if (booking.CustomerId != userId)
        {
            throw new AppException(ErrorCode.BOOKING_NOT_OWNER);
        }
        if (!IsActiveBooking(booking))
        {
            throw new AppException(ErrorCode.GPS_BOOKING_NOT_ACTIVE);
        }

        var now = DateTime.UtcNow;
        var session = await _trackingSessionRepository.GetByBookingIdAsync(bookingId, cancellationToken);
        if (session is null)
        {
            session = new TrackingSession
            {
                BookingId = booking.Id,
                CustomerId = booking.CustomerId,
                OwnerId = booking.OwnerId,
                VehicleId = booking.VehicleId,
                StartedAt = now,
                ConsentGiven = request.Granted,
                ConsentAt = request.Granted ? now : null,
                State = request.Granted ? "Active" : SessionStateDeclined,
                EndReason = request.Granted ? null : "sharingDeclined",
                UpdatedAt = now,
            };
            // Session mới nằm trong ChangeTracker (Added) — không gọi Update.
            await _trackingSessionRepository.AddAsync(session, cancellationToken);
        }
        else if (session.State == "Ended" || session.EndedAt is not null)
        {
            throw new AppException(ErrorCode.GPS_TRACKING_NOT_FOUND);
        }
        else if (request.Granted)
        {
            session.ConsentGiven = true;
            session.ConsentAt ??= now;
            session.State = "Active";
            session.EndReason = null;
            session.UpdatedAt = now;
            _trackingSessionRepository.Update(session);
        }
        else
        {
            session.ConsentGiven = false;
            // Chưa từng gửi điểm nào → "từ chối"; đã từng chia sẻ → "đã dừng".
            session.State = session.LastSeenAt is null ? SessionStateDeclined : SessionStatePaused;
            session.EndReason = session.State == SessionStateDeclined ? "sharingDeclined" : "sharingStopped";
            session.UpdatedAt = now;
            _trackingSessionRepository.Update(session);
        }

        await _trackingSessionRepository.SaveChangesAsync(cancellationToken);

        await _gpsRealtimeDispatcher.SendStatusChangedAsync(new GpsStatusChangedPayload
        {
            BookingId = booking.Id,
            Status = request.Granted ? "sharingStarted" : "sharingStopped",
            ServerTimestamp = now,
        }, cancellationToken);

        return new GpsSharingConsentResponse
        {
            BookingId = booking.Id,
            ConsentGiven = session.ConsentGiven,
            SharingState = ResolveSharingState(session),
            UpdatedAt = now,
        };
    }

    public async Task<OwnerTrackingOverviewResponse> GetOwnerActiveVehiclesAsync(CancellationToken cancellationToken = default)
    {
        var userId = _currentUserContext.UserId ?? throw new AppException(ErrorCode.UNAUTHORIZED);
        if (!await IsGpsTrackingEnabledAsync(cancellationToken))
        {
            return new OwnerTrackingOverviewResponse { ServerTimestamp = DateTime.UtcNow };
        }
        var bookings = await _bookingRepository.FindAsync(
            booking => booking.OwnerId == userId && ActiveBookingStatuses.Contains(booking.Status),
            cancellationToken);

        var response = new OwnerTrackingOverviewResponse { ServerTimestamp = DateTime.UtcNow };
        if (bookings.Count == 0)
        {
            return response;
        }

        var licensePlates = new Dictionary<long, string?>();
        foreach (var booking in bookings.OrderBy(booking => booking.StartDate))
        {
            var session = await _trackingSessionRepository.GetByBookingIdAsync(booking.Id, cancellationToken);
            var live = await BuildLivePositionAsync(booking, session, cancellationToken);

            if (!licensePlates.TryGetValue(booking.VehicleId, out var licensePlate))
            {
                var vehicle = await _bookingRepository.GetVehicleByIdAsync(booking.VehicleId, cancellationToken);
                licensePlate = vehicle?.LicensePlate;
                licensePlates[booking.VehicleId] = licensePlate;
            }

            response.Items.Add(new OwnerTrackingVehicleResponse
            {
                BookingId = booking.Id,
                BookingCode = booking.BookingCode,
                VehicleId = booking.VehicleId,
                LicensePlate = licensePlate,
                BookingStatus = booking.Status,
                SharingState = live.SharingState,
                State = live.State,
                Latitude = live.Latitude,
                Longitude = live.Longitude,
                SpeedKmh = live.SpeedKmh,
                Heading = live.Heading,
                IsMock = live.IsMock,
                LastUpdatedAt = live.LastUpdatedAt,
                TrackingActive = live.TrackingActive,
            });
        }

        return response;
    }

    public async Task CheckSessionsAsync(CancellationToken cancellationToken = default)
    {
        var now = DateTime.UtcNow;
        var staleAfter = TimeSpan.FromSeconds(GetConfigInt("GpsTracking:StaleAfterSeconds", 120));
        var sessions = await _trackingSessionRepository.GetOpenSessionsAsync(cancellationToken);
        if (sessions.Count == 0)
        {
            return;
        }

        var bookingIds = sessions.Select(session => session.BookingId).Distinct().ToList();
        var bookings = await _bookingRepository.FindAsync(booking => bookingIds.Contains(booking.Id), cancellationToken);
        var bookingById = bookings.ToDictionary(booking => booking.Id);

        foreach (var session in sessions)
        {
            if (cancellationToken.IsCancellationRequested)
            {
                break;
            }

            if (!bookingById.TryGetValue(session.BookingId, out var booking))
            {
                continue;
            }

            if (!IsActiveBooking(booking))
            {
                await EndSessionAsync(session, booking, "bookingEnded", now, cancellationToken);
                continue;
            }

            // Khách đã dừng chia sẻ / từ chối: không phải "mất tín hiệu", không quét stale.
            if (!session.ConsentGiven || session.State is SessionStatePaused or SessionStateDeclined)
            {
                continue;
            }

            if (session.State == "Active" && session.LastSeenAt is { } lastSeen && now - lastSeen > staleAfter)
            {
                session.State = "Stale";
                session.SignalLostCount++;
                session.UpdatedAt = now;
                _trackingSessionRepository.Update(session);
                await _trackingSessionRepository.SaveChangesAsync(cancellationToken);

                await PushStatusChangedAsync(booking, session, "lost",
                    "Xe mất tín hiệu định vị",
                    $"{booking.BookingCode}: Không nhận được vị trí mới từ {lastSeen.AddHours(7):HH:mm} (giờ Việt Nam). Khách thuê có thể đã tắt GPS hoặc mất kết nối.",
                    $"gps:stale:{booking.Id}:{session.SignalLostCount}", cancellationToken);
            }
        }
    }

    public async Task<string?> GetAddressAsync(long bookingId, double latitude, double longitude, CancellationToken cancellationToken = default)
    {
        await GetAccessibleBookingAsync(bookingId, cancellationToken);
        if (!IsValidCoordinate(latitude, longitude))
        {
            return null;
        }

        // Cache theo lưới ~11m (4 chữ số thập phân) để không gọi Goong mỗi 8s/điểm.
        var cacheKey = $"gps_addr:{bookingId}:{latitude.ToString("0.####", System.Globalization.CultureInfo.InvariantCulture)}:{longitude.ToString("0.####", System.Globalization.CultureInfo.InvariantCulture)}";
        return await _memoryCache.GetOrCreateAsync(cacheKey, async entry =>
        {
            entry.AbsoluteExpirationRelativeToNow = TimeSpan.FromMinutes(10);
            return await _goongPlaceService.ReverseGeocodeAsync(latitude, longitude, cancellationToken);
        });
    }

    /// <summary>
    /// Polyline phát lại chuyến: lấy log Mongo, tách các đoạn liền mạch (không nối qua gap),
    /// decimate từng đoạn về ≤ 1.000 điểm rồi map matching riêng từng đoạn.
    /// <para>
    /// Chuyến ĐANG THUÊ (InProgress/Returning): KHÔNG map matching — chỉ trả vị trí GPS thật,
    /// vẫn tách đoạn để client không nối thẳng qua lúc mất tín hiệu.
    /// </para>
    /// Geometry của matcher chỉ được dùng khi đủ tin cậy: không đứt leg (không có bước nhảy
    /// dài), không dài hơn quỹ đạo GPS quá 35% và tốc độ trung bình không vượt 150 km/h.
    /// Nếu không, dùng chuỗi điểm đã snap theo đúng thứ tự GPS — luôn liền mạch.
    /// </summary>
    public async Task<GpsRoadPathResponse> GetRoadPathAsync(long bookingId, CancellationToken cancellationToken = default)
    {
        var booking = await GetAccessibleBookingAsync(bookingId, cancellationToken);

        // v5: gap ngắn sau mất sóng (hầm) giữ chung đoạn; v4 có thể còn cache tuyến cụt ở đó.
        var cacheKey = $"gps_roadpath:v5:{bookingId}";
        if (_memoryCache.TryGetValue(cacheKey, out GpsRoadPathResponse? cached) && cached is not null)
        {
            return cached;
        }

        var session = await _trackingSessionRepository.GetByBookingIdAsync(bookingId, cancellationToken);
        var points = await _gpsPointLogService.GetRouteAsync(
            bookingId, session?.StartedAt, DateTime.UtcNow, GetConfigInt("GpsTracking:RouteLimit", 2000) * 2, cancellationToken);

        var response = new GpsRoadPathResponse { BookingId = booking.Id };
        if (points.Count < 2)
        {
            _memoryCache.Set(cacheKey, response, TimeSpan.FromMinutes(2));
            return response;
        }

        var gapSeconds = GetConfigInt("GpsTracking:MatchGapSeconds", DefaultMatchGapSeconds);
        var continuousSegments = SplitIntoSegments(points, gapSeconds);
        var maxPointsForMatching = GetConfigInt("GpsTracking:MaxMatchingPoints", 1000);

        if (IsActiveBooking(booking))
        {
            // Đang thuê: chỉ hiện vị trí thật, cache ngắn để thấy điểm mới.
            foreach (var segment in continuousSegments)
            {
                response.Segments.Add(new GpsPathSegment
                {
                    Matched = false,
                    Points = segment
                        .Select(point => new GpsLatLngPoint { Latitude = point.Latitude, Longitude = point.Longitude })
                        .ToList(),
                });
            }

            response.Path = response.Segments.SelectMany(segment => segment.Points).ToList();
            _memoryCache.Set(cacheKey, response, TimeSpan.FromSeconds(30));
            return response;
        }

        var anyMatched = false;
        foreach (var segment in continuousSegments)
        {
            List<double[]> path;
            var matched = false;
            if (segment.Count < 2)
            {
                path = segment.Select(point => new[] { point.Latitude, point.Longitude }).ToList();
            }
            else
            {
                (path, matched) = await BuildMatchedSegmentAsync(segment, maxPointsForMatching, cancellationToken);
            }

            anyMatched |= matched;
            response.Segments.Add(new GpsPathSegment
            {
                Matched = matched,
                Points = path.Select(pair => new GpsLatLngPoint { Latitude = pair[0], Longitude = pair[1] }).ToList(),
            });
        }

        response.Matched = anyMatched;
        response.Path = response.Segments.SelectMany(segment => segment.Points).ToList();

        // Chưa khớp được đường thì cache ngắn để mở lại trang và tự thử lại khi matcher hoạt động lại.
        var cacheTtl = !response.Matched ? TimeSpan.FromMinutes(5) : TimeSpan.FromMinutes(30);
        _memoryCache.Set(cacheKey, response, cacheTtl);
        return response;
    }

    /// <summary>
    /// Cắt trace thành các đoạn liền mạch: mất tín hiệu quá lâu, nhảy xa bất khả thi hoặc
    /// điểm báo status lỗi đều tạo ranh giới. Không bao giờ để client nối thẳng hai bên gap.
    /// </summary>
    internal static List<List<GpsPointDocument>> SplitIntoSegments(List<GpsPointDocument> points, int gapSeconds)
    {
        var segments = new List<List<GpsPointDocument>>();
        List<GpsPointDocument>? current = null;
        GpsPointDocument? previous = null;
        foreach (var point in points.OrderBy(point => point.Timestamp))
        {
            if (current is null || (previous is not null && IsGapBetween(previous, point, gapSeconds)))
            {
                current = [];
                segments.Add(current);
            }

            current.Add(point);
            previous = point;
        }

        return segments;
    }

    private static bool IsGapBetween(GpsPointDocument previous, GpsPointDocument current, int gapSeconds)
    {
        if (NormalizeStatus(previous.Status) != "ok" || NormalizeStatus(current.Status) != "ok")
        {
            return true;
        }

        var seconds = Math.Max(0, (current.Timestamp - previous.Timestamp).TotalSeconds);
        var meters = HaversineKm(previous.Latitude, previous.Longitude, current.Latitude, current.Longitude) * 1000;
        var maxMeters = Math.Max(300, seconds * MaxSegmentSpeedMetersPerSecond + 150);
        // Nhảy xa bất khả thi luôn là gap, kể cả khi thời gian ngắn.
        if (meters > maxMeters)
        {
            return true;
        }

        // Đứng yên (heartbeat khi đỗ, GPS trôi vài mét) không phải gap: giữ chung đoạn
        // để matcher có đủ ngữ cảnh và tuyến không bị cắt vụn.
        return seconds > gapSeconds && meters > MinGapMoveMeters;
    }

    private static List<GpsPointDocument> DecimateSegment(List<GpsPointDocument> points, int maxPoints)
    {
        if (points.Count <= maxPoints)
        {
            return points;
        }

        var step = Math.Max(1, (int)Math.Ceiling(points.Count / (double)maxPoints));
        var sampled = new List<GpsPointDocument>(maxPoints + 1);
        for (var index = 0; index < points.Count; index += step)
        {
            sampled.Add(points[index]);
        }

        if (!ReferenceEquals(sampled[^1], points[^1]))
        {
            sampled.Add(points[^1]);
        }

        return sampled;
    }

    /// <summary>
    /// Gộp mỗi cụm "đứng yên" (mọi điểm nằm trong bán kính nhỏ, kéo dài đủ lâu) về điểm cuối cụm —
    /// vị trí xe thực sự rời đi, và cũng là chỗ dừng cuối nếu cụm kết thúc chuyến.
    /// GPS trong hầm/bãi ngầm trôi qua lại vài chục mét; giữ nguyên từng điểm thì Geoapify match
    /// mỗi điểm sang một nhánh phố khác nhau và nối thành tam giác không ai lái.
    /// </summary>
    internal static List<GpsPointDocument> CollapseStationaryClusters(List<GpsPointDocument> points)
    {
        if (points.Count < 2)
        {
            return points;
        }

        var collapsed = new List<GpsPointDocument>(points.Count);
        var runStart = 0;
        for (var index = 1; index < points.Count; index++)
        {
            var driftMeters = HaversineKm(
                points[runStart].Latitude,
                points[runStart].Longitude,
                points[index].Latitude,
                points[index].Longitude) * 1000;
            if (driftMeters <= StationaryClusterRadiusMeters)
            {
                continue;
            }

            AppendRun(collapsed, points, runStart, index - 1);
            runStart = index;
        }

        AppendRun(collapsed, points, runStart, points.Count - 1);
        return collapsed;
    }

    private static void AppendRun(List<GpsPointDocument> output, List<GpsPointDocument> points, int start, int end)
    {
        var stationarySeconds = (points[end].Timestamp - points[start].Timestamp).TotalSeconds;
        if (end > start && stationarySeconds >= StationaryClusterMinSeconds)
        {
            output.Add(points[end]);
            return;
        }

        for (var index = start; index <= end; index++)
        {
            output.Add(points[index]);
        }
    }

    private async Task<(List<double[]> Path, bool Matched)> BuildMatchedSegmentAsync(
        List<GpsPointDocument> segment,
        int maxPointsForMatching,
        CancellationToken cancellationToken)
    {
        var gpsPoints = CollapseStationaryClusters(segment);
        var sampled = DecimateSegment(gpsPoints, maxPointsForMatching);
        var latLngs = sampled.Select(point => new[] { point.Latitude, point.Longitude }).ToList();
        // Timestamp thật của từng điểm đo giúp matching lọc vị trí phi lý (xe không thể di chuyển quá nhanh).
        var timestamps = sampled.Select(point => point.Timestamp).ToList();
        var matched = await _osrmMapMatcher.MatchAsync(latLngs, timestamps, cancellationToken);
        if (matched is null)
        {
            return (latLngs, false);
        }

        var trackKm = PolylineLengthKm(latLngs);
        var geometry = matched.Path is { Count: >= 2 } ? matched.Path : null;
        var anchors = matched.SnappedPoints is { Count: >= 2 } ? matched.SnappedPoints : latLngs;
        if (geometry is null || anchors.Count < 2)
        {
            return (anchors, false);
        }

        // Hành lang cho phép geometry lệch khỏi vệt GPS: tối thiểu 40 m, nới theo sai số GPS thực tế.
        var corridorMeters = Math.Max(MaxGeometryOffsetMeters, 2 * MedianAccuracyMeters(sampled));
        // Đi qua từng mốc GPS thật, chèn geometry bám phố giữa hai mốc khi chặng đó hợp lý.
        // Kiểm tra theo TỪNG chặng (không loại cả tuyến) để chặng xấu chỉ bị nối thẳng.
        var anchored = BuildAnchoredPath(anchors, geometry, corridorMeters, out var usedGeometry);
        var anchoredKm = PolylineLengthKm(anchored);
        var durationSeconds = (sampled[^1].Timestamp - sampled[0].Timestamp).TotalSeconds;
        var averageSpeedKmh = durationSeconds > 0 ? anchoredKm * 3600.0 / durationSeconds : 0;
        // Chặn geometry "dựng đường" vòng xa: vừa so với quỹ đạo GPS, vừa so với thời gian thực.
        var usable = usedGeometry
            && trackKm > 0
            && anchoredKm <= trackKm * MaxGeometryDetourRatio
            && averageSpeedKmh <= MaxPlaybackSpeedKmh;
        return usable ? (anchored, true) : (anchors, false);
    }

    private static double PolylineLengthKm(List<double[]> points)
    {
        double total = 0;
        for (var index = 1; index < points.Count; index++)
        {
            total += HaversineKm(points[index - 1][0], points[index - 1][1], points[index][0], points[index][1]);
        }

        return total;
    }

    /// <summary>
    /// Geometry map matching bị đứt leg (matcher không nối được hai điểm) tạo ra bước nhảy dài.
    /// Nối thẳng hai đỉnh đó sẽ vẽ đường cắt ngang nhà cửa/sông — nhìn như "ô vuông".
    /// </summary>
    private static bool HasLongJump(List<double[]> points, double maxJumpMeters)
    {
        var maxJumpKm = maxJumpMeters / 1000.0;
        for (var index = 1; index < points.Count; index++)
        {
            if (HaversineKm(points[index - 1][0], points[index - 1][1], points[index][0], points[index][1]) > maxJumpKm)
            {
                return true;
            }
        }

        return false;
    }

    /// <summary>
    /// Dựng polyline phát lại <b>đi qua đúng vị trí snap của từng điểm GPS</b> theo thứ tự thời gian,
    /// chèn geometry bám phố giữa hai mốc khi đoạn đó hợp lý.
    /// <para>
    /// Vì sao phải neo theo mốc: geometry của Geoapify chỉ là "đường nó dựng giữa các điểm khớp".
    /// Với tuyến đi–về trên cùng con phố, nó có thể bỏ hẳn lượt về hoặc đẩy lượt về sang đường
    /// song song → tuyến bị hụt/quẹo sai. Neo theo mốc giữ đủ khúc quẹo thật và tổng chiều dài
    /// khớp quỹ đạo GPS, mà đoạn giữa hai mốc vẫn bám đường phố.
    /// </para>
    /// </summary>
    private static List<double[]> BuildAnchoredPath(List<double[]> anchors, List<double[]> geometry, double corridorMeters, out bool usedGeometry)
    {
        usedGeometry = false;
        var path = new List<double[]> { anchors[0] };
        if (anchors.Count < 2)
        {
            return path;
        }

        var assigned = AssignAnchorsToGeometry(anchors, geometry);
        for (var index = 1; index < anchors.Count; index++)
        {
            var from = anchors[index - 1];
            var to = anchors[index];
            var start = assigned[index - 1];
            var end = assigned[index];
            var chordMeters = HaversineKm(from[0], from[1], to[0], to[1]) * 1000;

            if (end > start)
            {
                var slice = geometry.GetRange(start, end - start + 1);
                var sliceMeters = PolylineLengthKm(slice) * 1000;
                // Đoạn bám phố chỉ dùng khi không vòng quá xa, không đứt khúc và không đi lạc khỏi
                // hướng thật của chặng; nếu không thì nối thẳng hai mốc.
                var plausible = sliceMeters <= Math.Max(chordMeters * MaxHopDetourRatio, chordMeters + 120)
                    && !HasLongJump(slice, MaxGeometryJumpMeters)
                    && StaysNearChord(slice, from, to, Math.Max(corridorMeters, chordMeters * 0.45));
                if (plausible)
                {
                    usedGeometry = true;
                    for (var k = 1; k < slice.Count; k++)
                    {
                        AppendIfNew(path, slice[k]);
                    }
                }
            }

            AppendIfNew(path, to);
        }

        return path;
    }

    /// <summary>
    /// Đoạn geometry có nằm quanh đường thẳng nối hai mốc không? Matcher hay đẩy cả chặng sang
    /// đường song song/vòng qua dãy phố khác — kiểm tra này loại đúng chặng đó mà vẫn cho phép
    /// đường cong và khúc quẹo (dung sai nới theo độ dài chặng).
    /// </summary>
    private static bool StaysNearChord(List<double[]> slice, double[] from, double[] to, double maxOffsetMeters)
    {
        foreach (var vertex in slice)
        {
            if (DistanceToSegmentMeters(vertex, from, to) > maxOffsetMeters)
            {
                return false;
            }
        }

        return true;
    }

    /// <summary>
    /// Gán mỗi mốc GPS vào đỉnh geometry gần nhất trong một cửa sổ tiến về trước.
    /// Cửa sổ + ràng buộc đơn điệu tránh việc tuyến đi–về trùng phố bị khớp nhầm sang lượt đối diện.
    /// </summary>
    private static int[] AssignAnchorsToGeometry(List<double[]> anchors, List<double[]> geometry)
    {
        var assigned = new int[anchors.Count];
        // Cửa sổ đủ rộng để nhảy qua đoạn geometry dư, nhưng không vượt quá số đỉnh thật
        // (geometry ngắn hơn 40 đỉnh vẫn phải chạy được, nếu không Math.Clamp ném lỗi).
        var span = geometry.Count / Math.Max(1, anchors.Count) * 8;
        var window = Math.Min(geometry.Count - 1, Math.Max(8, span));
        var cursor = 0;
        for (var index = 0; index < anchors.Count; index++)
        {
            var best = cursor;
            var bestDistance = double.MaxValue;
            var limit = Math.Min(geometry.Count - 1, cursor + window);
            for (var k = cursor; k <= limit; k++)
            {
                var distance = HaversineKm(anchors[index][0], anchors[index][1], geometry[k][0], geometry[k][1]);
                if (distance < bestDistance)
                {
                    bestDistance = distance;
                    best = k;
                }
            }

            assigned[index] = best;
            cursor = best;
        }

        return assigned;
    }

    private static void AppendIfNew(List<double[]> path, double[] point)
    {
        var last = path[^1];
        if (Math.Abs(last[0] - point[0]) < 1e-7 && Math.Abs(last[1] - point[1]) < 1e-7)
        {
            return;
        }

        path.Add(point);
    }

    /// <summary>
    /// Matcher hay đẩy tuyến đi–về sang đường song song rồi nối lại thành vòng (chênh 40–80 m
    /// so với vệt GPS). Nhìn trên bản đồ thành "ô vuông" dù tổng chiều dài chỉ hơn vài phần trăm.
    /// Vì vậy mọi đỉnh geometry phải nằm trong hành lang quanh vệt GPS thật.
    /// </summary>
    private static bool StaysWithinCorridor(List<double[]> geometry, List<double[]> track, double maxOffsetMeters)
    {
        foreach (var vertex in geometry)
        {
            var nearest = double.MaxValue;
            for (var index = 1; index < track.Count; index++)
            {
                var distance = DistanceToSegmentMeters(vertex, track[index - 1], track[index]);
                if (distance < nearest)
                {
                    nearest = distance;
                    if (nearest <= maxOffsetMeters)
                    {
                        break;
                    }
                }
            }

            if (nearest > maxOffsetMeters)
            {
                return false;
            }
        }

        return true;
    }

    /// <summary>Khoảng cách từ một điểm tới đoạn thẳng giữa hai điểm GPS (xấp xỉ phẳng, đủ chính xác ở quy mô chuyến đi).</summary>
    private static double DistanceToSegmentMeters(double[] point, double[] start, double[] end)
    {
        const double metersPerDegreeLatitude = 111_320.0;
        var metersPerDegreeLongitude = metersPerDegreeLatitude * Math.Cos(start[0] * Math.PI / 180.0);
        var pointX = (point[1] - start[1]) * metersPerDegreeLongitude;
        var pointY = (point[0] - start[0]) * metersPerDegreeLatitude;
        var segmentX = (end[1] - start[1]) * metersPerDegreeLongitude;
        var segmentY = (end[0] - start[0]) * metersPerDegreeLatitude;
        var lengthSquared = segmentX * segmentX + segmentY * segmentY;
        var t = lengthSquared <= 0 ? 0 : Math.Clamp((pointX * segmentX + pointY * segmentY) / lengthSquared, 0, 1);
        var dx = pointX - t * segmentX;
        var dy = pointY - t * segmentY;
        return Math.Sqrt(dx * dx + dy * dy);
    }

    /// <summary>Trung vị sai số GPS: bền hơn trung bình khi vài điểm trong nhà báo sai số 100 m.</summary>
    private static double MedianAccuracyMeters(List<GpsPointDocument> points)
    {
        var values = points
            .Where(point => point.AccuracyMeters is > 0)
            .Select(point => point.AccuracyMeters!.Value)
            .OrderBy(value => value)
            .ToList();
        return values.Count == 0 ? 0 : values[values.Count / 2];
    }

    public async Task<GpsTripSummaryResponse> GetSummaryAsync(long bookingId, CancellationToken cancellationToken = default)
    {
        var booking = await GetAccessibleBookingAsync(bookingId, cancellationToken);
        var session = await _trackingSessionRepository.GetByBookingIdAsync(bookingId, cancellationToken);
        var persisted = await _trackingSessionRepository.GetSummaryByBookingIdAsync(bookingId, cancellationToken);

        if (persisted is not null)
        {
            return new GpsTripSummaryResponse
            {
                BookingId = booking.Id,
                DistanceKm = persisted.DistanceKm,
                MaxSpeedKmh = persisted.MaxSpeedKmh,
                AvgSpeedKmh = persisted.AvgSpeedKmh,
                PointCount = persisted.PointCount,
                SignalLostCount = persisted.SignalLostCount,
                StartedAt = persisted.StartedAt,
                EndedAt = persisted.EndedAt,
                Persisted = true,
            };
        }

        // Chưa có bản tổng hợp (chuyến còn diễn ra, Mongo trống hoặc job chưa chạy): tính tạm.
        var from = session?.StartedAt ?? booking.StartDate;
        var points = await _gpsPointLogService.GetRouteAsync(bookingId, from, DateTime.UtcNow, GetConfigInt("GpsTracking:RouteLimit", 2000) * 2, cancellationToken);
        var speeds = points.Where(point => point.SpeedKmh.HasValue).Select(point => point.SpeedKmh!.Value).ToList();
        return new GpsTripSummaryResponse
        {
            BookingId = booking.Id,
            DistanceKm = (decimal)ComputeTotalDistanceKm(points),
            MaxSpeedKmh = (decimal)(speeds.Count > 0 ? speeds.Max() : 0),
            AvgSpeedKmh = (decimal)(speeds.Count > 0 ? speeds.Average() : 0),
            PointCount = points.Count,
            SignalLostCount = session?.SignalLostCount ?? 0,
            StartedAt = session?.StartedAt,
            EndedAt = session?.EndedAt,
            Persisted = false,
        };
    }

    public async Task<Booking> GetAccessibleBookingAsync(long bookingId, CancellationToken cancellationToken = default)
    {
        var userId = _currentUserContext.UserId ?? throw new AppException(ErrorCode.UNAUTHORIZED);
        var booking = await _bookingRepository.GetByIdAsync(bookingId, cancellationToken)
            ?? throw new AppException(ErrorCode.BOOKING_NOT_FOUND);
        if (booking.CustomerId != userId && booking.OwnerId != userId)
        {
            throw new AppException(ErrorCode.BOOKING_NOT_OWNER);
        }

        return booking;
    }

    private async Task EndSessionAsync(TrackingSession session, Booking booking, string reason, DateTime now, CancellationToken cancellationToken)
    {
        session.EndedAt = now;
        session.EndReason = reason;
        session.State = "Ended";
        session.UpdatedAt = now;
        _trackingSessionRepository.Update(session);

        // Tổng hợp cuối chuyến: log Mongo có thể bị TTL xóa nên con số cốt lõi lưu Postgres.
        try
        {
            var points = await _gpsPointLogService.GetPointsAsync(booking.Id, session.StartedAt, now, cancellationToken);
            var summary = await _trackingSessionRepository.GetSummaryByBookingIdAsync(booking.Id, cancellationToken)
                ?? new TripSummary { BookingId = booking.Id };
            summary.DistanceKm = (decimal)ComputeTotalDistanceKm(points);
            summary.MaxSpeedKmh = (decimal)(points.Count > 0 ? points.Max(point => point.SpeedKmh ?? 0) : 0);
            var speeds = points.Where(point => point.SpeedKmh.HasValue).Select(point => point.SpeedKmh!.Value).ToList();
            summary.AvgSpeedKmh = (decimal)(speeds.Count > 0 ? speeds.Average() : 0);
            summary.PointCount = points.Count;
            summary.SignalLostCount = session.SignalLostCount;
            summary.StartedAt = session.StartedAt;
            summary.EndedAt = now;
            if (summary.Id == 0)
            {
                await _trackingSessionRepository.AddSummaryAsync(summary, cancellationToken);
            }
        }
        catch (Exception exception)
        {
            _logger.LogWarning(exception, "Failed to compute trip summary for booking {BookingId}.", booking.Id);
        }

        await _trackingSessionRepository.SaveChangesAsync(cancellationToken);

        await _gpsRealtimeDispatcher.SendStatusChangedAsync(new GpsStatusChangedPayload
        {
            BookingId = booking.Id,
            Status = "ended",
            ServerTimestamp = now,
        }, cancellationToken);
    }

    private async Task PushStatusChangedAsync(Booking booking, TrackingSession session, string status, string title, string body, string deduplicationKey, CancellationToken cancellationToken)
    {
        await _gpsRealtimeDispatcher.SendStatusChangedAsync(new GpsStatusChangedPayload
        {
            BookingId = booking.Id,
            Status = status,
            ServerTimestamp = DateTime.UtcNow,
        }, cancellationToken);

        await _notificationService.CreateAsync(new CreateNotificationRequest
        {
            UserId = booking.OwnerId,
            Type = "GPS",
            Title = title,
            Body = body,
            DataJson = JsonSerializer.Serialize(new
            {
                bookingId = booking.Id,
                bookingCode = booking.BookingCode,
                status,
                sessionId = session.Id,
                targetPath = "OwnerBookingDetail",
            }),
            Channel = "InApp",
            DeduplicationKey = deduplicationKey,
        }, cancellationToken);
    }

    private int GetConfigInt(string key, int fallback)
        => int.TryParse(_configuration[key], out var value) && value > 0 ? value : fallback;

    private static bool IsActiveBooking(Booking booking) => ActiveBookingStatuses.Contains(booking.Status);

    private static string NormalizeStatus(string? status) => ValidPointStatuses.Contains(status) ? status! : "ok";

    private async Task<GpsLivePositionResponse> BuildLivePositionAsync(Booking booking, TrackingSession? session, CancellationToken cancellationToken)
    {
        var response = new GpsLivePositionResponse
        {
            BookingId = booking.Id,
            TrackingActive = IsActiveBooking(booking),
            SharingState = ResolveSharingState(session),
        };

        if (session is null)
        {
            return response; // chưa có phiên: state = none
        }

        response.LastUpdatedAt = session.LastSeenAt;
        if (response.SharingState is SharingStatePaused or SharingStateDeclined)
        {
            // Khách đã tắt chia sẻ: không trả toạ độ, kể cả khi Redis còn dữ liệu cũ.
            return response;
        }

        var live = await _gpsLivePositionStore.GetAsync(booking.Id, cancellationToken);
        if (live is not null)
        {
            response.State = "live";
            response.Latitude = live.Latitude;
            response.Longitude = live.Longitude;
            response.SpeedKmh = live.SpeedKmh;
            response.Heading = live.Heading;
            response.IsMock = live.IsMock;
            response.Status = live.Status;
            response.LastUpdatedAt = live.ServerTimestamp;
            return response;
        }

        // Redis hết hạn = quá lâu không có cập nhật. Quyết định live/stale theo
        // LastSeenAt (thời gian thật) thay vì cờ session — reload trang vẫn đúng
        // ngay cả khi cờ Stale chưa kịp cập nhật hoặc Redis hết hạn sớm hơn ngưỡng.
        var staleAfter = TimeSpan.FromSeconds(GetConfigInt("GpsTracking:StaleAfterSeconds", 120));
        var isFresh = session.LastSeenAt is { } lastSeen && DateTime.UtcNow - lastSeen <= staleAfter;
        // Chưa từng nhận điểm nào (khách mới đồng ý chia sẻ) → "none", không phải "mất tín hiệu".
        response.State = session.State == "Ended" || session.EndedAt is not null
            ? "ended"
            : session.LastSeenAt is null ? "none"
            : isFresh ? "live" : "stale";
        response.Latitude = session.LastLatitude is not null ? (double)session.LastLatitude : null;
        response.Longitude = session.LastLongitude is not null ? (double)session.LastLongitude : null;
        return response;
    }

    private static string ResolveSharingState(TrackingSession? session)
    {
        if (session is null)
        {
            return SharingStateNotShared;
        }
        if (session.State == "Ended" || session.EndedAt is not null)
        {
            return SharingStateEnded;
        }

        return session.State switch
        {
            SessionStatePaused => SharingStatePaused,
            SessionStateDeclined => SharingStateDeclined,
            _ => session.ConsentGiven ? SharingStateSharing : SharingStateNotShared,
        };
    }

    private static bool IsValidCoordinate(double latitude, double longitude)
        => Math.Abs(latitude) <= 90 && Math.Abs(longitude) <= 180 && (latitude != 0 || longitude != 0);

    /// <summary>
    /// Quãng đường tích luỹ giữa các mốc log. Bỏ qua dịch chuyển nhỏ hơn ngưỡng nhiễu
    /// (điện thoại đặt yên vẫn nhảy vài mét): nếu cộng hết, chuyến 300 m bị thổi lên 360 m.
    /// </summary>
    private const double DistanceNoiseMeters = 8;

    private static double ComputeTotalDistanceKm(List<GpsPointDocument> points)
    {
        var ordered = points.OrderBy(point => point.Timestamp).ToList();
        double total = 0;
        for (var index = 1; index < ordered.Count; index++)
        {
            var stepKm = HaversineKm(
                ordered[index - 1].Latitude, ordered[index - 1].Longitude,
                ordered[index].Latitude, ordered[index].Longitude);
            if (stepKm * 1000 < DistanceNoiseMeters)
            {
                continue;
            }

            total += stepKm;
        }

        return total;
    }

    private static double HaversineKm(double latitude1, double longitude1, double latitude2, double longitude2)
    {
        const double earthRadiusKm = 6371.0;
        var dLat = (latitude2 - latitude1) * Math.PI / 180.0;
        var dLon = (longitude2 - longitude1) * Math.PI / 180.0;
        var a = Math.Pow(Math.Sin(dLat / 2), 2)
            + Math.Cos(latitude1 * Math.PI / 180.0) * Math.Cos(latitude2 * Math.PI / 180.0) * Math.Pow(Math.Sin(dLon / 2), 2);
        return 2 * earthRadiusKm * Math.Asin(Math.Min(1, Math.Sqrt(a)));
    }
}
