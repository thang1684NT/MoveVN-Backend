using FluentAssertions;
using MoveVN.Application.Modules.GpsTracking.Services;
using MoveVN.Domain.Documents;

namespace MoveVN.Tests;

public class GpsStationaryClusterTests
{
    private static readonly DateTime Start = new(2026, 11, 17, 10, 50, 0, DateTimeKind.Utc);

    private static GpsPointDocument Point(int secondsFromStart, double northMeters)
        => new()
        {
            Timestamp = Start.AddSeconds(secondsFromStart),
            Latitude = 16.0345 + northMeters / 111_320d,
            Longitude = 108.2224,
            Status = "ok",
        };

    [Fact]
    public void StationaryJitterCluster_CollapsesToLastPoint()
    {
        // Vào hầm/bãi ngầm: 2 phút loanh quanh trong 40 m.
        var points = new List<GpsPointDocument>
        {
            Point(0, 0),
            Point(17, 30),
            Point(34, 35),
            Point(70, 20),
            Point(120, 40),
        };

        var collapsed = GpsTrackingService.CollapseStationaryClusters(points);

        collapsed.Should().ContainSingle();
        collapsed[0].Timestamp.Should().Be(points[4].Timestamp);
    }

    [Fact]
    public void MovingTrace_IsUntouched()
    {
        var points = new List<GpsPointDocument>
        {
            Point(0, 0),
            Point(16, 100),
            Point(32, 200),
            Point(48, 300),
            Point(64, 400),
        };

        var collapsed = GpsTrackingService.CollapseStationaryClusters(points);

        collapsed.Should().HaveCount(5);
        collapsed.Select(point => point.Timestamp).Should().Equal(points.Select(point => point.Timestamp));
    }

    [Fact]
    public void BriefDriftBelowMinDuration_IsKept()
    {
        var points = new List<GpsPointDocument>
        {
            Point(0, 0),
            Point(20, 30),
        };

        var collapsed = GpsTrackingService.CollapseStationaryClusters(points);

        collapsed.Should().HaveCount(2);
    }

    [Fact]
    public void StopMidTrip_CollapsesOnlyTheStop()
    {
        var points = new List<GpsPointDocument>
        {
            Point(0, 0),
            Point(20, 100),
            Point(40, 200),
            Point(100, 205),
            Point(160, 210),
            Point(180, 208),
            Point(240, 350),
        };

        var collapsed = GpsTrackingService.CollapseStationaryClusters(points);

        collapsed.Should().HaveCount(4);
        collapsed.Select(point => point.Timestamp).Should().Equal(
            points[0].Timestamp,
            points[1].Timestamp,
            points[5].Timestamp,
            points[6].Timestamp);
    }
}
