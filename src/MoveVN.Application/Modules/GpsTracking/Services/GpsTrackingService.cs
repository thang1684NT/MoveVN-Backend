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
    private readonly IGpsRealtimeDispatcher _gpsRealtimeDispatcher;
    private readonly INotificationService _notificationService;
    private readonly IGoongPlaceService _goongPlaceService;
    private readonly IMemoryCache _memoryCache;
    private readonly IConfiguration _configuration;
    private readonly ILogger<GpsTrackingService> _logger;

    public GpsTrackingService(
        ICurrentUserContext currentUserContext,
        IBookingRepository bookingRepository,
        ITrackingSessionRepository trackingSessionRepository,
        IGpsLivePositionStore gpsLivePositionStore,
        IGpsPointLogService gpsPointLogService,
        IGpsRealtimeDispatcher gpsRealtimeDispatcher,
        INotificationService notificationService,
        IGoongPlaceService goongPlaceService,
        IMemoryCache memoryCache,
        IConfiguration configuration,
        ILogger<GpsTrackingService> logger)
    {
        _currentUserContext = currentUserContext;
        _bookingRepository = bookingRepository;
        _trackingSessionRepository = trackingSessionRepository;
        _gpsLivePositionStore = gpsLivePositionStore;
        _gpsPointLogService = gpsPointLogService;
        _gpsRealtimeDispatcher = gpsRealtimeDispatcher;
        _notificationService = notificationService;
        _goongPlaceService = goongPlaceService;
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
        var session = await _trackingSessionRepository.GetByBookingIdAsync(bookingId, cancellationToken);
        var restored = false;
        var isNewSession = false;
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
            await _trackingSessionRepository.AddAsync(session, cancellationToken);
        }
        else if (session.State == "Stale")
        {
            session.State = "Active";
            restored = true;
        }

        var last = request.Points[^1];
        session.LastSeenAt = now;
        session.LastLatitude = (decimal)last.Latitude;
        session.LastLongitude = (decimal)last.Longitude;
        // Session vừa AddAsync đã nằm trong ChangeTracker (state Added) nên KHÔNG được
        // gọi Update — Id vẫn là giá trị tạm và EF sẽ từ chối đổi sang Modified.
        if (!isNewSession)
        {
            _trackingSessionRepository.Update(session);
        }
        await _trackingSessionRepository.SaveChangesAsync(cancellationToken);

        // Vị trí sống: Redis TTL tự hết hạn → chủ xe thấy "mất tín hiệu" mà không cần quét.
        var liveTtl = TimeSpan.FromSeconds(Math.Max(60, GetConfigInt("GpsTracking:LiveTtlSeconds", 120)));
        await _gpsLivePositionStore.SetAsync(new GpsLivePosition(
            booking.Id, last.Latitude, last.Longitude, last.SpeedKmh, last.Heading, last.IsMock,
            NormalizeStatus(last.Status), now), liveTtl, cancellationToken);

        // Log thô xuống MongoDB — lỗi log không được chặn luồng realtime.
        try
        {
            var documents = request.Points.Select(point => new GpsPointDocument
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
