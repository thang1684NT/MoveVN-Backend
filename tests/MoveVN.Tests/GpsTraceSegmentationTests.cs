using FluentAssertions;
using MoveVN.Application.Modules.GpsTracking.Services;
using MoveVN.Domain.Documents;

namespace MoveVN.Tests;

public class GpsTraceSegmentationTests
{
    private static readonly DateTime Start = new(2026, 1, 1, 12, 0, 0, DateTimeKind.Utc);

    private static GpsPointDocument Point(DateTime time, double northMeters = 0, string status = "ok")
        => new()
        {
            Timestamp = time,
            Latitude = 10.7769 + northMeters / 111_320d,
            Longitude = 106.7009,
            Status = status,
        };

    [Fact]
    public void ContinuousPoints_StayInOneSegment()
    {
        var points = new List<GpsPointDocument>
        {
            Point(Start),
            Point(Start.AddSeconds(20), 20),
            Point(Start.AddSeconds(40), 40),
        };

        var segments = GpsTrackingService.SplitIntoSegments(points, 120);

        segments.Should().ContainSingle();
        segments[0].Should().HaveCount(3);
    }

    [Fact]
    public void TimeGapBeyondThreshold_StartsNewSegment()
    {
        var points = new List<GpsPointDocument>
        {
            Point(Start),
            Point(Start.AddSeconds(30), 20),
            Point(Start.AddSeconds(200), 260),
        };

        var segments = GpsTrackingService.SplitIntoSegments(points, 120);

        segments.Should().HaveCount(2);
        segments[0].Should().HaveCount(2);
        segments[1].Should().HaveCount(1);
    }

    [Fact]
    public void ShortHopAfterSignalLoss_StaysInOneSegment()
    {
        // Vào hầm ~106 m rồi mất GPS 27 phút: vẫn là chặng xe đã đi, phải match chứ không cắt.
        var points = new List<GpsPointDocument>
        {
            Point(Start),
            Point(Start.AddSeconds(1646), 106),
        };

        var segments = GpsTrackingService.SplitIntoSegments(points, 120);

        segments.Should().ContainSingle();
    }

    [Fact]
    public void ParkedHeartbeat_StaysInOneSegment()
    {
        // Đỗ 5 phút, GPS trôi 2 m: heartbeat chứ không phải mất tín hiệu.
        var points = new List<GpsPointDocument>
        {
            Point(Start),
            Point(Start.AddSeconds(300), 2),
            Point(Start.AddSeconds(600), 3),
        };

        var segments = GpsTrackingService.SplitIntoSegments(points, 120);

        segments.Should().ContainSingle();
        segments[0].Should().HaveCount(3);
    }

    [Fact]
    public void ImplausibleJump_StartsNewSegment()
    {
        var points = new List<GpsPointDocument>
        {
            Point(Start),
            Point(Start.AddSeconds(10), 1_000),
        };

        var segments = GpsTrackingService.SplitIntoSegments(points, 120);

        segments.Should().HaveCount(2);
    }

    [Fact]
    public void PlausibleFastMove_StaysInOneSegment()
    {
        // 300 m trong 10 giây ≈ 108 km/h — nhanh nhưng hợp lý.
        var points = new List<GpsPointDocument>
        {
            Point(Start),
            Point(Start.AddSeconds(10), 300),
        };

        var segments = GpsTrackingService.SplitIntoSegments(points, 120);

        segments.Should().ContainSingle();
    }

    [Fact]
    public void NonOkStatus_IsIsolated()
    {
        var points = new List<GpsPointDocument>
        {
            Point(Start),
            Point(Start.AddSeconds(10), 10, "gps_off"),
            Point(Start.AddSeconds(20), 20),
        };

        var segments = GpsTrackingService.SplitIntoSegments(points, 120);

        segments.Should().HaveCount(3);
        segments.Select(segment => segment.Count).Should().Equal(1, 1, 1);
    }

    [Fact]
    public void UnsortedPoints_AreOrderedBeforeSplitting()
    {
        var points = new List<GpsPointDocument>
        {
            Point(Start.AddSeconds(30), 30),
            Point(Start),
            Point(Start.AddSeconds(10), 10),
        };

        var segments = GpsTrackingService.SplitIntoSegments(points, 120);

        segments.Should().ContainSingle();
        segments[0].Select(point => point.Timestamp).Should().BeInAscendingOrder();
    }
}
