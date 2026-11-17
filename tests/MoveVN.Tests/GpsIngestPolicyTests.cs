using FluentAssertions;
using Microsoft.Extensions.Caching.Memory;
using MoveVN.Application.Modules.GpsTracking.DTOs;
using MoveVN.Application.Modules.GpsTracking.Interfaces;
using MoveVN.Application.Modules.GpsTracking.Services;

namespace MoveVN.Tests;

public class GpsIngestPolicyTests
{
    private static readonly DateTime Start = new(2026, 1, 1, 12, 0, 0, DateTimeKind.Utc);

    private static GpsIngestPolicy CreatePolicy() => new(new MemoryCache(new MemoryCacheOptions()));

    /// <summary>Điểm cách mốc gốc <paramref name="northMeters"/> mét về phía bắc.</summary>
    private static GpsPointRequest Point(double northMeters, double? speedKmh, double? accuracyMeters, DateTime time)
        => new()
        {
            Latitude = 10.7769 + northMeters / 111_320d,
            Longitude = 106.7009,
            SpeedKmh = speedKmh,
            AccuracyMeters = accuracyMeters,
            ClientTimestamp = time,
        };

    private static GpsIngestDecision Evaluate(GpsIngestPolicy policy, GpsPointRequest point, DateTime nowUtc)
        => policy.Evaluate(1, [point], nowUtc)[0];

    [Fact]
    public void FirstPoint_IsAlwaysAccepted_EvenWithHugeAccuracy()
    {
        var policy = CreatePolicy();

        var decision = Evaluate(policy, Point(0, 25, 500, Start), Start);

        decision.Accepted.Should().BeTrue();
        decision.PersistLog.Should().BeTrue();
        decision.PersistSession.Should().BeTrue();
    }

    [Fact]
    public void PoorAccuracy_AfterFirstPoint_SkipsLogButKeepsHeartbeat()
    {
        var policy = CreatePolicy();
        Evaluate(policy, Point(0, 30, 10, Start), Start);

        // 5s sau: chưa tới nhịp phiên/live → không ghi gì, nhưng KHÔNG bị coi là nhiễu chết.
        var early = Evaluate(policy, Point(2, 30, 60, Start.AddSeconds(5)), Start.AddSeconds(5));
        early.Accepted.Should().BeTrue();
        early.PersistLog.Should().BeFalse();
        early.PersistSession.Should().BeFalse();

        // 70s sau: tới nhịp heartbeat → chủ xe vẫn thấy "xe còn sống".
        var late = Evaluate(policy, Point(4, 30, 60, Start.AddSeconds(70)), Start.AddSeconds(70));
        late.Accepted.Should().BeTrue();
        late.PersistLog.Should().BeFalse();
        late.PersistSession.Should().BeTrue();
        late.PersistLivePosition.Should().BeTrue();
    }

    [Fact]
    public void Stationary_JitterWithinMinRadius_IsPinnedToAnchor()
    {
        var policy = CreatePolicy();
        var anchor = Point(0, 0, 5, Start);
        Evaluate(policy, anchor, Start);

        // accuracy 5m → bán kính 15m (sàn); lệch 10m vẫn là đứng yên.
        var decision = Evaluate(policy, Point(10, 0, 5, Start.AddSeconds(8)), Start.AddSeconds(8));

        decision.Accepted.Should().BeTrue();
        decision.Latitude.Should().BeApproximately(anchor.Latitude, 1e-9);
        decision.Longitude.Should().BeApproximately(anchor.Longitude, 1e-9);
        decision.SpeedKmh.Should().Be(0);
    }

    [Fact]
    public void Stationary_WiderAccuracy_WidensRadius()
    {
        var policy = CreatePolicy();
        var anchor = Point(0, 0, 30, Start);
        Evaluate(policy, anchor, Start);

        // accuracy 30m → bán kính 60m; lệch 50m vẫn bị ghim.
        var decision = Evaluate(policy, Point(50, 0, 30, Start.AddSeconds(8)), Start.AddSeconds(8));

        decision.Latitude.Should().BeApproximately(anchor.Latitude, 1e-9);
        decision.SpeedKmh.Should().Be(0);
    }

    [Fact]
    public void Stationary_MovingBeyondRadius_IsNotPinned()
    {
        var policy = CreatePolicy();
        Evaluate(policy, Point(0, 0, 5, Start), Start);
        Evaluate(policy, Point(10, 0, 5, Start.AddSeconds(8)), Start.AddSeconds(8));

        // 40m khỏi mốc / 30m khỏi điểm trước: vượt bán kính 15m → xe đã rời chỗ.
        var decision = Evaluate(policy, Point(40, 0, 5, Start.AddSeconds(16)), Start.AddSeconds(16));

        decision.Accepted.Should().BeTrue();
        decision.Latitude.Should().BeNull();
        decision.SpeedKmh.Should().BeNull();
    }

    [Fact]
    public void ParkedLongEnough_RequiresMoreThanResumeThresholdToMoveAgain()
    {
        var policy = CreatePolicy();
        var anchor = Point(0, 0, 20, Start);
        Evaluate(policy, anchor, Start);

        // Đỗ 6 phút: ngưỡng chạy lại = max(30m, 2×20m) = 40m.
        var near = Evaluate(policy, Point(35, 0, 20, Start.AddMinutes(6)), Start.AddMinutes(6));
        near.Latitude.Should().BeApproximately(anchor.Latitude, 1e-9);

        var far = Evaluate(policy, Point(100, 0, 20, Start.AddMinutes(6).AddSeconds(8)), Start.AddMinutes(6).AddSeconds(8));
        far.Latitude.Should().BeNull();
        far.SpeedKmh.Should().BeNull();
    }

    [Fact]
    public void AccuracyAboveThreshold_DoesNotPolluteStationaryAnchor()
    {
        var policy = CreatePolicy();
        var anchor = Point(0, 0, 5, Start);
        Evaluate(policy, anchor, Start);

        // Điểm nhiễu 80m là heartbeat, không được dời mốc đỗ về đó. Điểm tốt kế tiếp
        // ở 80m phải được coi là "rời chỗ" (null = dùng toạ độ client), không bị ghim về 80m.
        Evaluate(policy, Point(80, 0, 80, Start.AddSeconds(8)), Start.AddSeconds(8));
        var decision = Evaluate(policy, Point(80, 0, 5, Start.AddSeconds(10)), Start.AddSeconds(10));

        decision.Accepted.Should().BeTrue();
        decision.Latitude.Should().BeNull();
    }
}
