using System.Text.Json;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.Logging;
using MoveVN.Application.Modules.GpsTracking.Interfaces;

namespace MoveVN.Infrastructure.Services;

/// <summary>
/// Gọi OSRM /match để map matching. Dùng server công cộng router.project-osrm.org
/// (demo chỉ nhận 10 toạ độ/request và ~1 request/s) — caller phải tự decimate + cache.
/// Có thể tự host OSRM và đặt OSRM_BASE_URL khi cần nâng cấp; timestamps hiện chưa dùng.
/// </summary>
public class OsrmMapMatcher : IOsrmMapMatcher
{
    private static int _missingConfigLogged;

    private readonly HttpClient _httpClient;
    private readonly ILogger<OsrmMapMatcher> _logger;
    private readonly bool _enabled;

    public OsrmMapMatcher(HttpClient httpClient, IConfiguration configuration, ILogger<OsrmMapMatcher> logger)
    {
        var baseUrl = configuration["OSRM_BASE_URL"];
        _httpClient = httpClient;
        _logger = logger;

        if (!string.IsNullOrWhiteSpace(baseUrl)
            && Uri.TryCreate(baseUrl.TrimEnd('/'), UriKind.Absolute, out var baseUri)
            && (baseUri.Scheme == Uri.UriSchemeHttp || baseUri.Scheme == Uri.UriSchemeHttps))
        {
            _httpClient.BaseAddress = baseUri;
            _enabled = true;
        }
        else
        {
            // Thiếu cấu hình không được làm sập API: caller sẽ fallback nối điểm GPS thô.
            _enabled = false;
            if (Interlocked.Exchange(ref _missingConfigLogged, 1) == 0)
            {
                _logger.LogWarning("OSRM_BASE_URL chưa cấu hình hoặc không hợp lệ — playback sẽ nối điểm GPS thô thay vì map matching.");
            }
        }
    }

    public async Task<MapMatchResult?> MatchAsync(List<double[]> latLngs, List<DateTime>? timestampsUtc = null, CancellationToken cancellationToken = default)
    {
        if (!_enabled || latLngs is not { Count: >= 2 })
        {
            return null;
        }

        // OSRM nhận "lng,lat" — ngược với [lat,lng] của mình.
        var coords = string.Join(";", latLngs.Select(point =>
            $"{point[1].ToString("0.######", System.Globalization.CultureInfo.InvariantCulture)},{point[0].ToString("0.######", System.Globalization.CultureInfo.InvariantCulture)}"));
        var requestUri = $"/match/v1/driving/{coords}?overview=full&geometries=geojson";

        try
        {
            using var response = await _httpClient.GetAsync(requestUri, cancellationToken);
            response.EnsureSuccessStatusCode();
            await using var stream = await response.Content.ReadAsStreamAsync(cancellationToken);
            using var document = await JsonDocument.ParseAsync(stream, cancellationToken: cancellationToken);

            var root = document.RootElement;
            if (root.ValueKind != JsonValueKind.Object || !root.TryGetProperty("matchings", out var matchings))
            {
                return null;
            }

            var path = new List<double[]>();
            foreach (var matching in matchings.EnumerateArray())
            {
                if (!matching.TryGetProperty("geometry", out var geometry)
                    || !geometry.TryGetProperty("coordinates", out var coordinates))
                {
                    continue;
                }

                foreach (var coordinate in coordinates.EnumerateArray())
                {
                    // GeoJSON: [lng, lat] → đổi lại [lat, lng].
                    var lng = coordinate[0].GetDouble();
                    var lat = coordinate[1].GetDouble();
                    var last = path.Count > 0 ? path[^1] : null;
                    if (last is not null && Math.Abs(last[0] - lat) < 1e-7 && Math.Abs(last[1] - lng) < 1e-7)
                    {
                        continue; // bỏ điểm trùng liền kề
                    }

                    path.Add([lat, lng]);
                }
            }

            return path.Count >= 2 ? new MapMatchResult(path, null) : null;
        }
        catch (Exception exception) when (exception is HttpRequestException or JsonException or TaskCanceledException or InvalidOperationException or UriFormatException)
        {
            _logger.LogWarning(exception, "OSRM map matching failed; falling back to straight-line path.");
            return null;
        }
    }
}
