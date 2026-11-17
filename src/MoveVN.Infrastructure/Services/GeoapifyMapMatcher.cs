using System.Text;
using System.Text.Json;
using System.Text.Json.Serialization;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.Logging;
using MoveVN.Application.Modules.GpsTracking.Interfaces;

namespace MoveVN.Infrastructure.Services;

/// <summary>
/// Map matching qua Geoapify Map Matching API (POST /v1/mapmatching):
/// snap chuỗi GPS thô vào lưới đường OSM, gửi kèm timestamp để tính tốc độ thực
/// và loại điểm phi lý. Tối đa 1.000 điểm/request; trả MultiLineString theo đường.
/// Key lấy từ biến môi trường / .env (GEOAPIFY_API_KEY), KHÔNG để trong appsettings.
/// Thiếu key hoặc API lỗi → trả null để caller fallback nối điểm GPS thô.
/// </summary>
public class GeoapifyMapMatcher : IOsrmMapMatcher
{
    private static int _missingConfigLogged;

    private readonly HttpClient _httpClient;
    private readonly ILogger<GeoapifyMapMatcher> _logger;
    private readonly bool _enabled;

    // JsonSerializer bỏ qua property null (timestamp tùy chọn) và không đếm số câu.
    private static readonly JsonSerializerOptions SerializerOptions = new()
    {
        DefaultIgnoreCondition = JsonIgnoreCondition.WhenWritingNull,
    };

    public GeoapifyMapMatcher(HttpClient httpClient, IConfiguration configuration, ILogger<GeoapifyMapMatcher> logger)
    {
        _httpClient = httpClient;
        _logger = logger;

        var apiKey = configuration["GEOAPIFY_API_KEY"];
        if (!string.IsNullOrWhiteSpace(apiKey))
        {
            _apiKey = apiKey.Trim();
            _enabled = true;
        }
        else
        {
            // Thiếu key không được làm sập API: caller sẽ fallback nối điểm GPS thô.
            _apiKey = null;
            _enabled = false;
            if (Interlocked.Exchange(ref _missingConfigLogged, 1) == 0)
            {
                _logger.LogWarning("GEOAPIFY_API_KEY chưa cấu hình — playback sẽ nối điểm GPS thô thay vì map matching Geoapify.");
            }
        }
    }

    private readonly string? _apiKey;
    public async Task<MapMatchResult?> MatchAsync(List<double[]> latLngs, List<DateTime>? timestampsUtc = null, CancellationToken cancellationToken = default)
    {
        if (!_enabled || _apiKey is null || latLngs is not { Count: >= 2 })
        {
            return null;
        }

        // GeoJSON: [lng, lat] — ngược với [lat, lng] của mình.
        var waypoints = latLngs.Select((point, index) => new
        {
            location = new[] { point[1], point[0] },
            timestamp = timestampsUtc is not null && timestampsUtc.Count > index ? timestampsUtc[index].ToUniversalTime().ToString("o") : null,
        });
        var payload = JsonSerializer.Serialize(new { mode = "drive", waypoints }, SerializerOptions);

        try
        {
            using var content = new StringContent(payload, Encoding.UTF8, "application/json");
            using var response = await _httpClient.PostAsync($"/v1/mapmatching?apiKey={Uri.EscapeDataString(_apiKey)}", content, cancellationToken);
            response.EnsureSuccessStatusCode();
            await using var stream = await response.Content.ReadAsStreamAsync(cancellationToken);
            using var document = await JsonDocument.ParseAsync(stream, cancellationToken: cancellationToken);

            var root = document.RootElement;
            if (root.ValueKind != JsonValueKind.Object
                || !root.TryGetProperty("features", out var features)
                || features.ValueKind != JsonValueKind.Array
                || features.GetArrayLength() == 0)
            {
                return null;
            }

            var feature = features[0];
            if (!feature.TryGetProperty("geometry", out var geometry)
                || !geometry.TryGetProperty("coordinates", out var coordinates)
                || coordinates.ValueKind != JsonValueKind.Array)
            {
                return null;
            }

            // MultiLineString: mảng các LineString, mỗi LineString là mảng [lng,lat] — nối liền theo thứ tự.
            // Lưu ý: đây là geometry của ROUTE mà Geoapify dựng giữa các điểm khớp; với tuyến khứ hồi
            // nó có thể dài hơn thực tế rất nhiều và không liền mạch → chỉ dùng làm phương án dự phòng.
            var path = new List<double[]>();
            foreach (var line in coordinates.EnumerateArray())
            {
                if (line.ValueKind != JsonValueKind.Array)
                {
                    continue;
                }

                foreach (var coordinate in line.EnumerateArray())
                {
                    if (coordinate.ValueKind != JsonValueKind.Array || coordinate.GetArrayLength() < 2)
                    {
                        continue;
                    }

                    var lng = coordinate[0].GetDouble();
                    var lat = coordinate[1].GetDouble();
                    var last = path.Count > 0 ? path[^1] : null;
                    if (last is not null && Math.Abs(last[0] - lat) < 1e-7 && Math.Abs(last[1] - lng) < 1e-7)
                    {
                        continue; // bỏ điểm trùng liền kề giữa các LineString
                    }

                    path.Add([lat, lng]);
                }
            }

            // properties.waypoints: vị trí ĐÃ SNAP của từng điểm GPS theo đúng thứ tự gửi lên —
            // nguồn chuẩn để phát lại (liền mạch, đúng tiến trình thời gian, không bị bắt nhầm
            // lượt khi tuyến đi/về trùng phố). Điểm không khớp được giữ nguyên toạ độ gốc.
            var snapped = new List<(int Index, double[] Point)>();
            if (feature.TryGetProperty("properties", out var properties)
                && properties.ValueKind == JsonValueKind.Object
                && properties.TryGetProperty("waypoints", out var matchedWaypoints)
                && matchedWaypoints.ValueKind == JsonValueKind.Array)
            {
                foreach (var waypoint in matchedWaypoints.EnumerateArray())
                {
                    if (waypoint.ValueKind != JsonValueKind.Object
                        || !waypoint.TryGetProperty("location", out var location)
                        || location.ValueKind != JsonValueKind.Array
                        || location.GetArrayLength() < 2)
                    {
                        continue;
                    }

                    var index = waypoint.TryGetProperty("original_index", out var originalIndex)
                        && originalIndex.ValueKind == JsonValueKind.Number
                        ? originalIndex.GetInt32()
                        : snapped.Count;
                    snapped.Add((index, [location[1].GetDouble(), location[0].GetDouble()]));
                }
            }

            var snappedPoints = new List<double[]>();
            foreach (var item in snapped.OrderBy(item => item.Index))
            {
                var last = snappedPoints.Count > 0 ? snappedPoints[^1] : null;
                if (last is not null && Math.Abs(last[0] - item.Point[0]) < 1e-7 && Math.Abs(last[1] - item.Point[1]) < 1e-7)
                {
                    continue; // xe đứng yên: bỏ điểm trùng liền kề
                }

                snappedPoints.Add(item.Point);
            }

            if (path.Count < 2 && snappedPoints.Count < 2)
            {
                return null;
            }

            return new MapMatchResult(path, snappedPoints.Count >= 2 ? snappedPoints : null);
        }
        catch (Exception exception) when (exception is HttpRequestException or JsonException or TaskCanceledException or InvalidOperationException or UriFormatException)
        {
            _logger.LogWarning(exception, "Geoapify map matching failed; falling back to straight-line path.");
            return null;
        }
    }
}
