using Microsoft.EntityFrameworkCore;
using MoveVN.Infrastructure.Persistence;

namespace MoveVN.Infrastructure.Services.Assistant;

public sealed record AssistantCanarySample(string Variant, string Status, string WorkClass, double? LatencyMs);
public sealed record AssistantCanaryDecision(bool Rollback, string? Reason);

// No automatic promotion. Missing samples hold the configured cohort instead of implying success.
public sealed class AssistantCanaryGuard(AppDbContext db, AssistantRolloutService rollout)
{
    public async Task<AssistantCanaryDecision> EvaluateAsync(DateTime now, CancellationToken ct = default)
    {
        var options = await rollout.GetAsync(ct);
        if (!options.Enabled || options.KillSwitch) return new(false, null);
        var end = new DateTime(now.Year, now.Month, now.Day, now.Hour, 0, 0, DateTimeKind.Utc);
        var start = end.AddHours(-2);
        var split = end.AddHours(-1);
        var rows = await db.AssistantOperationReceipts.AsNoTracking().Where(x => x.Kind == "turn" && x.AcceptedAt >= start && x.AcceptedAt < end)
            .Select(x => new { x.Variant, x.Status, x.WorkClass, x.AcceptedAt, x.CompletedAt, x.ErrorCode }).ToListAsync(ct);
        var samples = rows.Where(x => x.ErrorCode is not ("AI_QUEUE_BUSY" or "AI_QUEUE_DEADLINE_EXCEEDED"))
            .Select(x => new { x.AcceptedAt, Sample = new AssistantCanarySample(x.Variant ?? "v2", x.Status, x.WorkClass ?? "business",
                x.CompletedAt.HasValue && x.Status is "Completed" or "Failed" or "Cancelled" ? Math.Max(0, (x.CompletedAt!.Value - x.AcceptedAt).TotalMilliseconds) : null) }).ToArray();
        var decision = Evaluate(samples.Where(x => x.AcceptedAt < split).Select(x => x.Sample).ToArray(), samples.Where(x => x.AcceptedAt >= split).Select(x => x.Sample).ToArray());
        if (decision.Rollback) await rollout.EmergencyRollbackAsync(decision.Reason!, ct);
        return decision;
    }

    public static AssistantCanaryDecision Evaluate(IReadOnlyList<AssistantCanarySample> previous, IReadOnlyList<AssistantCanarySample> current)
    {
        if (ErrorRegression(previous) && ErrorRegression(current)) return new(true, "technical_error_regression");
        foreach (var workClass in new[] { "normal", "complex" })
            if (LatencyRegression(previous, workClass) && LatencyRegression(current, workClass)) return new(true, "latency_regression_" + workClass);
        return new(false, null);
    }

    private static bool ErrorRegression(IReadOnlyList<AssistantCanarySample> samples)
    {
        var variant = samples.Where(x => x.Variant == "v3").ToArray();
        if (variant.Length < 100) return false;
        var failed = variant.Count(x => x.Status == "Failed") / (double)variant.Length;
        if (failed > .10) return true;
        var control = samples.Where(x => x.Variant != "v3").ToArray();
        return control.Length >= 100 && failed > .05 && failed - control.Count(x => x.Status == "Failed") / (double)control.Length >= .02;
    }

    private static bool LatencyRegression(IReadOnlyList<AssistantCanarySample> samples, string workClass)
    {
        bool Matches(AssistantCanarySample sample) => workClass == "complex" ? sample.WorkClass == "complex" : sample.WorkClass is not ("complex" or "small_talk" or "smalltalk");
        var variant = samples.Where(x => x.Variant == "v3" && Matches(x) && x.LatencyMs.HasValue).Select(x => x.LatencyMs!.Value);
        var control = samples.Where(x => x.Variant != "v3" && Matches(x) && x.LatencyMs.HasValue).Select(x => x.LatencyMs!.Value);
        var actual = AssistantRolloutService.P95(variant, 50);
        var baseline = AssistantRolloutService.P95(control, 50);
        return actual.HasValue && baseline.HasValue && actual > (workClass == "complex" ? 45000 : 30000) && actual > baseline * 1.5;
    }
}
