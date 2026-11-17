using System.Net;
using System.Text;
using FluentAssertions;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.Logging.Abstractions;
using MoveVN.Infrastructure.Services;

namespace MoveVN.Tests;

/// <summary>
/// GeoapifyMapMatcher: không key → không gọi mạng; HTTP lỗi → null (fallback nối thẳng);
/// request dùng [lng,lat] + timestamp ISO; parse MultiLineString GeoJSON về [lat,lng],
/// bỏ điểm trùng liền kề giữa các LineString.
/// </summary>
public class GeoapifyMapMatcherTests
{
    [Fact]
    public async Task Missing_api_key_returns_null_without_network_call()
    {
        var matcher = Create(_ => throw new Exception("Must not send"), withKey: false);

        (await matcher.MatchAsync([[21.02, 105.8], [21.03, 105.81]])).Should().BeNull();
    }

    [Fact]
    public async Task Parses_multilinestring_into_lat_lng_path_without_adjacent_duplicates()
    {
        var matcher = Create(_ => Json(HttpStatusCode.OK,
            """
            {"type":"FeatureCollection","features":[{"type":"Feature","properties":{},"geometry":{"type":"MultiLineString","coordinates":[
              [[105.8000,21.0200],[105.8050,21.0250]],
              [[105.8050,21.0250],[105.8100,21.0300],[105.8150,21.0350]]
            ]}}]}
            """));

        var result = await matcher.MatchAsync([[21.02, 105.8], [21.03, 105.81]]);

        result.Should().NotBeNull();
        var path = result!.Path;
        path.Should().HaveCount(4);
        path[0].Should().Equal(21.02, 105.8); // đổi sang [lat, lng]
        path[1].Should().Equal(21.025, 105.805); // điểm trùng liền kề giữa 2 LineString bị bỏ
        path[2].Should().Equal(21.03, 105.81);
        path[3].Should().Equal(21.035, 105.815);
    }

    [Fact]
    public async Task Sends_geojson_coordinates_iso_timestamps_and_api_key()
    {
        string? requestPath = null;
        string? requestBody = null;
        var matcher = Create(request =>
        {
            requestPath = request.RequestUri!.AbsolutePath + request.RequestUri.Query;
            requestBody = request.Content!.ReadAsStringAsync().GetAwaiter().GetResult();
            return Json(HttpStatusCode.OK,
                """{"features":[{"geometry":{"type":"MultiLineString","coordinates":[[[105.8,21.02],[105.81,21.03]]]}}]}""");
        });

        await matcher.MatchAsync(
            [[21.02, 105.8], [21.03, 105.81]],
            [DateTime.Parse("2026-11-16T01:00:00Z"), DateTime.Parse("2026-11-16T01:00:30Z")]);

        requestPath.Should().Be("/v1/mapmatching?apiKey=test-key");
        requestBody.Should().Contain("\"location\":[105.8,21.02]"); // GeoJSON: lng trước lat
        requestBody.Should().Contain("2026-11-16T01:00:00");
        requestBody.Should().Contain("\"mode\":\"drive\"");
    }

    [Fact]
    public async Task Unmatched_trace_returns_null_for_straight_line_fallback()
    {
        var matcher = Create(_ => Json(HttpStatusCode.OK, """{"features":[]}"""));

        (await matcher.MatchAsync([[21.02, 105.8], [21.03, 105.81]])).Should().BeNull();
    }

    [Theory]
    [InlineData(401)]
    [InlineData(429)]
    [InlineData(500)]
    public async Task Http_errors_fall_back_to_null(int status)
    {
        var matcher = Create(_ => Json((HttpStatusCode)status, "{}"));

        (await matcher.MatchAsync([[21.02, 105.8], [21.03, 105.81]])).Should().BeNull();
    }

    private static GeoapifyMapMatcher Create(Func<HttpRequestMessage, HttpResponseMessage> respond, bool withKey = true)
    {
        var handler = new RecordingHandler(respond);
        var configuration = new ConfigurationBuilder();
        if (withKey)
        {
            configuration.AddInMemoryCollection(new Dictionary<string, string?> { ["GEOAPIFY_API_KEY"] = "test-key" });
        }

        return new GeoapifyMapMatcher(
            new HttpClient(handler) { BaseAddress = new Uri("https://api.geoapify.com/") },
            configuration.Build(),
            NullLogger<GeoapifyMapMatcher>.Instance);
    }

    private static HttpResponseMessage Json(HttpStatusCode status, string body) => new(status)
    {
        Content = new StringContent(body, Encoding.UTF8, "application/json"),
    };

    private sealed class RecordingHandler(Func<HttpRequestMessage, HttpResponseMessage> respond) : HttpMessageHandler
    {
        protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken)
            => Task.FromResult(respond(request));
    }
}
