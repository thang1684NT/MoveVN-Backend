using FluentAssertions;
using MoveVN.Infrastructure.Services.Assistant;

namespace MoveVN.Tests;

public sealed class AssistantCanaryTests
{
    [Fact]
    public void One_bad_request_at_five_percent_does_not_trigger_population_rollback()
    {
        AssistantCanarySample[] few = [new("v3", "Failed", "business", 90000), new("v2", "Completed", "business", 1000)];
        AssistantCanaryGuard.Evaluate(few, few).Rollback.Should().BeFalse();
    }

    [Fact]
    public void Repeated_high_error_windows_roll_back_with_enough_samples()
    {
        var window = Enumerable.Range(0, 100).Select(index => new AssistantCanarySample("v3", index < 20 ? "Failed" : "Completed", "business", 1000)).ToArray();
        AssistantCanaryGuard.Evaluate(window, window).Should().Be(new AssistantCanaryDecision(true, "technical_error_regression"));
        AssistantCanaryGuard.Evaluate([], window).Rollback.Should().BeFalse();
    }

    [Fact]
    public void Latency_warn_threshold_does_not_become_the_emergency_rollback_threshold()
    {
        var warning = Latency(20000, 10000);
        AssistantCanaryGuard.Evaluate(warning, warning).Rollback.Should().BeFalse();
        var severe = Latency(40000, 10000);
        AssistantCanaryGuard.Evaluate(severe, severe).Reason.Should().Be("latency_regression_normal");
    }

    [Fact]
    public void Complex_emergency_threshold_is_forty_five_seconds()
    {
        var window = Latency(50000, 20000).Select(sample => sample with { WorkClass = "complex" }).ToArray();
        AssistantCanaryGuard.Evaluate(window, window).Reason.Should().Be("latency_regression_complex");
    }

    private static AssistantCanarySample[] Latency(double variant, double baseline) => Enumerable.Range(0, 50)
        .SelectMany(_ => new[] { new AssistantCanarySample("v3", "Completed", "business", variant), new AssistantCanarySample("v2", "Completed", "business", baseline) }).ToArray();
}
