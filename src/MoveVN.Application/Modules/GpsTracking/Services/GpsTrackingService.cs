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
using MoveVN.Domain.Documents;
using MoveVN.Domain.Entities;

namespace MoveVN.Application.Modules.GpsTracking.Services;

public class GpsTrackingService : IGpsTrackingService
{
    /// <summary>Booking đang thuê mới được track (khớp cách xác định "ongoing" của BookingService).</summary>
    private static readonly string[] ActiveBookingStatuses = ["InProgress", "Returning"];
    private static readonly string[] ValidPointStatuses = ["ok", "gps_off", "no_network"];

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
        _logger = logger;
    }

    public async Task<GpsPointsAcceptedResponse> AddPointsAsync(long bookingId, CreateGpsPointsRequest request, CancellationToken cancellationToken = default)
    {
        var userId = _currentUserContext.UserId ?? throw new AppException(ErrorCode.UNAUTHORIZED);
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
            acceptedPoints.Add(point);
            if (decision.PersistLog) logPoints.Add(point);
            if (decision.PersistLivePosition) livePoint = point;
            if (decision.PersistSession) sessionPoint = point;
        }

        var session = await _trackingSessionRepository.GetByBookingIdAsync(bookingId, cancellationToken);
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
        var session = await _trackingSessionRepository.GetByBookingIdAsync(bookingId, cancellationToken);
        var response = new GpsLivePositionResponse
        {
            BookingId = booking.Id,
            TrackingActive = IsActiveBooking(booking),
        };

        if (session is null)
        {
            return response; // chưa có điểm nào: state = none
        }

        response.LastUpdatedAt = session.LastSeenAt;
        var live = await _gpsLivePositionStore.GetAsync(bookingId, cancellationToken);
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
        response.State = session.State == "Ended" || session.EndedAt is not null
            ? "ended"
            : isFresh ? "live" : "stale";
        response.Latitude = session.LastLatitude is not null ? (double)session.LastLatitude : null;
        response.Longitude = session.LastLongitude is not null ? (double)session.LastLongitude : null;
        return response;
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
            LastSeenAt = session.LastSeenAt,
            SignalLostCount = session.SignalLostCount,
            TrackingActive = IsActiveBooking(booking),
        };
    }

    public async Task<RequestGpsEnableResponse> RequestGpsEnableAsync(long bookingId, CancellationToken cancellationToken = default)
    {
        var userId = _currentUserContext.UserId ?? throw new AppException(ErrorCode.UNAUTHORIZED);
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
    /// Polyline phát lại chuyến: lấy log Mongo, decimate về ≤ 95 điểm (giới hạn của
    /// OSRM public server) rồi map matching. Kết quả cache 30 phút theo booking.
    /// OSRM lỗi/không match → fallback nối thẳng các điểm decimate (Matched=false).
    /// </summary>
    public async Task<GpsRoadPathResponse> GetRoadPathAsync(long bookingId, CancellationToken cancellationToken = default)
    {
        var booking = await GetAccessibleBookingAsync(bookingId, cancellationToken);

        var cacheKey = $"gps_roadpath:{bookingId}";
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

        // Decimate giữ đều các điểm (OSRM public nhận tối đa ~100 tọa độ/request).
        const int maxPointsForMatching = 95;
        var step = Math.Max(1, (int)Math.Ceiling(points.Count / (double)maxPointsForMatching));
        var sampled = points.Where((_, index) => index % step == 0).ToList();
        if (sampled[^1] != points[^1])
        {
            sampled.Add(points[^1]);
        }

        var latLngs = sampled.Select(point => new[] { point.Latitude, point.Longitude }).ToList();
        var matched = await _osrmMapMatcher.MatchAsync(latLngs, cancellationToken);
        if (matched is { Count: >= 2 } path)
        {
            response.Matched = true;
            response.Path = path.Select(pair => new GpsLatLngPoint { Latitude = pair[0], Longitude = pair[1] }).ToList();
        }
        else
        {
            response.Path = latLngs.Select(pair => new GpsLatLngPoint { Latitude = pair[0], Longitude = pair[1] }).ToList();
        }

        // Chuyến chưa kết thúc hoặc chưa khớp được đường thì cache ngắn để mở lại trang
        // thấy điểm mới và tự thử lại khi OSRM hoạt động trở lại.
        var cacheTtl = !response.Matched
            ? TimeSpan.FromMinutes(5)
            : IsActiveBooking(booking) ? TimeSpan.FromMinutes(2) : TimeSpan.FromMinutes(30);
        _memoryCache.Set(cacheKey, response, cacheTtl);
        return response;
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

    private static bool IsValidCoordinate(double latitude, double longitude)
        => Math.Abs(latitude) <= 90 && Math.Abs(longitude) <= 180 && (latitude != 0 || longitude != 0);

    private static double ComputeTotalDistanceKm(List<GpsPointDocument> points)
    {
        var ordered = points.OrderBy(point => point.Timestamp).ToList();
        double total = 0;
        for (var index = 1; index < ordered.Count; index++)
        {
            total += HaversineKm(
                ordered[index - 1].Latitude, ordered[index - 1].Longitude,
                ordered[index].Latitude, ordered[index].Longitude);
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
