using System.Buffers.Binary;
using System.Security.Cryptography;
using System.Text.Json;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Configuration;
using MoveVN.Application.Common.Exceptions;
using MoveVN.Domain.Entities;
using MoveVN.Infrastructure.Persistence;

namespace MoveVN.Infrastructure.Services.Assistant;

public sealed record AssistantRolloutOptions(bool Enabled, int RolloutPercent, bool KillSwitch);
public sealed record AssistantRuntimeMetrics(int WindowMinutes, int Accepted, int Completed, int Failed, int Queued,
    int Projecting, double? P95NormalMs, double? P95ComplexMs, double? P95SmallTalkMs, int AdmissionRejected,
    AssistantRolloutOptions Rollout, int NormalSamples, int ComplexSamples, int SmallTalkSamples);
public sealed record AssistantPromotionReadiness(bool OfflineValidated, bool CanStartCanary, bool CanIncrease, string Reason,
    int RequiredPerClass, int NormalSamples, int ComplexSamples, int Conversations, double? P95NormalMs, double? P95ComplexMs, double FailureRate, DateTime? StageStartedAt,
    double AdmissionRejectionRate = 0, double? TokenRatio = null);

// Uses existing feature flags; assignment is stored by the caller on the conversation.
public sealed class AssistantRolloutService(AppDbContext db, IConfiguration? configuration = null)
{
    public const string V3Flag = "assistant_v3";
    public const string KillFlag = "assistant_v3_kill_switch";

    public async Task<AssistantRolloutOptions> GetAsync(CancellationToken ct = default)
    {
        var rows = await db.FeatureFlags.AsNoTracking().Where(x => x.FlagKey == V3Flag || x.FlagKey == KillFlag).ToListAsync(ct);
        var version = rows.FirstOrDefault(x => x.FlagKey == V3Flag);
        return new(version?.IsEnabled ?? false, version?.RolloutPercent ?? 0, rows.FirstOrDefault(x => x.FlagKey == KillFlag)?.IsEnabled ?? false);
    }

    public async Task<AssistantRolloutOptions> SaveAsync(AssistantRolloutOptions options, long actorId, CancellationToken ct = default)
    {
        if (options.RolloutPercent is < 0 or > 100) throw new ValidationException(["Rollout percent must be between 0 and 100."]);
        await using var transaction = await db.Database.BeginTransactionAsync(ct);
        if (db.Database.ProviderName?.Contains("Npgsql", StringComparison.Ordinal) == true)
            await db.Database.ExecuteSqlRawAsync("SELECT pg_advisory_xact_lock(79130562234)", ct);
        var rows = await db.FeatureFlags.Where(x => x.FlagKey == V3Flag || x.FlagKey == KillFlag).ToListAsync(ct);
        var existing = rows.FirstOrDefault(x => x.FlagKey == V3Flag);
        var current = new AssistantRolloutOptions(existing?.IsEnabled ?? false, existing?.RolloutPercent ?? 0, rows.FirstOrDefault(x => x.FlagKey == KillFlag)?.IsEnabled ?? false);
        if (options == current) return current;
        if (options.Enabled && !options.KillSwitch && options.RolloutPercent > 0)
        {
            var readiness = await PromotionReadinessAsync(ct);
            var activating = !current.Enabled || current.KillSwitch || current.RolloutPercent == 0;
            if (!readiness.OfflineValidated) throw new ValidationException(["ASSISTANT_PROMOTION_OFFLINE_REQUIRED"]);
            if (activating && options.RolloutPercent > 5) throw new ValidationException(["ASSISTANT_PROMOTION_START_AT_FIVE"]);
            if (!activating && options.RolloutPercent > current.RolloutPercent)
            {
                var nextStage = current.RolloutPercent < 5 ? 5 : current.RolloutPercent < 25 ? 25 : current.RolloutPercent < 50 ? 50 : 100;
                if (options.RolloutPercent > nextStage || !readiness.CanIncrease) throw new ValidationException(["ASSISTANT_PROMOTION_NOT_READY"]);
            }
        }
        foreach (var key in new[] { V3Flag, KillFlag })
        {
            var row = rows.FirstOrDefault(x => x.FlagKey == key);
            if (row == null) { row = new FeatureFlag { FlagKey = key }; db.FeatureFlags.Add(row); }
            row.IsEnabled = key == V3Flag ? options.Enabled : options.KillSwitch;
            row.RolloutPercent = key == V3Flag ? (byte)options.RolloutPercent : (byte)100;
            row.Description = key == V3Flag ? "Assistant V3 conversation rollout" : "Assistant V3 emergency rollback";
            row.UpdatedBy = actorId; row.UpdatedAt = DateTime.UtcNow;
        }
        await db.SaveChangesAsync(ct);
        await transaction.CommitAsync(ct);
        return options;
    }

    public async Task<bool> IsV3Async(Guid conversationId, CancellationToken ct = default) => SelectV3(conversationId, await GetAsync(ct));

    public async Task<AssistantPromotionReadiness> PromotionReadinessAsync(CancellationToken ct = default)
    {
        var offline = configuration?.GetValue("Assistant:V3:OfflineValidated", false) ?? false;
        var flag = await db.FeatureFlags.AsNoTracking().SingleOrDefaultAsync(x => x.FlagKey == V3Flag, ct);
        var required = flag?.RolloutPercent >= 50 ? 200 : flag?.RolloutPercent >= 25 ? 100 : 60;
        var stage = flag?.UpdatedAt ?? DateTime.UtcNow;
        var attempts = await db.AssistantOperationReceipts.AsNoTracking()
            .Where(x => x.AcceptedAt >= stage && (x.Kind == "turn" || x.Kind == "admission_rejected"))
            .Select(x => new { x.Kind, x.ConversationId, x.Variant, x.WorkClass, x.Status, x.AcceptedAt, x.CompletedAt, x.ResultJson }).ToListAsync(ct);
        var rows = attempts.Where(x => x.Kind == "turn" && x.Variant == "v3" && x.Status is "Completed" or "Failed" or "Cancelled").ToList();
        var normal = rows.Where(x => x.WorkClass is not ("complex" or "small_talk" or "smalltalk") && x.CompletedAt >= x.AcceptedAt).Select(x => (x.CompletedAt!.Value - x.AcceptedAt).TotalMilliseconds).ToArray();
        var complex = rows.Where(x => x.WorkClass == "complex" && x.CompletedAt >= x.AcceptedAt).Select(x => (x.CompletedAt!.Value - x.AcceptedAt).TotalMilliseconds).ToArray();
        var normalP95 = P95(normal); var complexP95 = P95(complex);
        var conversations = rows.Select(x => x.ConversationId).Distinct().Count();
        var failureRate = rows.Count == 0 ? 0 : rows.Count(x => x.Status == "Failed") / (double)rows.Count;
        var admissionRate = attempts.Count == 0 ? 0 : attempts.Count(x => x.Kind == "admission_rejected") / (double)attempts.Count;
        var usages = attempts.Where(x => x.Kind == "turn" && x.Status is "Completed" or "Failed" && x.WorkClass is not ("small_talk" or "smalltalk"))
            .Select(x => new { x.Variant, Class = x.WorkClass == "complex" ? "complex" : "normal", Usage = ReadUsage(x.ResultJson) }).ToArray();
        double? tokenRatio = 0;
        foreach (var workClass in new[] { "normal", "complex" })
        {
            var treatment = usages.Where(x => x.Variant == "v3" && x.Class == workClass).ToArray();
            var control = usages.Where(x => x.Variant == "v2" && x.Class == workClass).ToArray();
            if (treatment.Length == 0 || control.Length < 30 || treatment.Any(x => !x.Usage.HasValue) || control.Any(x => !x.Usage.HasValue))
            { tokenRatio = null; break; }
            var treatmentMean = treatment.Average(x => (double)x.Usage!.Value);
            var controlMean = control.Average(x => (double)x.Usage!.Value);
            tokenRatio = Math.Max(tokenRatio!.Value, controlMean > 0 ? treatmentMean / controlMean : treatmentMean == 0 ? 1 : double.PositiveInfinity);
        }
        var reason = !offline ? "offline_gate" : flag == null || flag.UpdatedAt > DateTime.UtcNow.AddHours(-24) ? "stage_too_young"
            : normal.Length < required || complex.Length < required || conversations < 20 ? "insufficient_samples"
            : normalP95 > 15000 || complexP95 > 30000 ? "latency_target" : failureRate > .02 ? "failure_rate"
            : admissionRate > .05 ? "admission_rejections" : tokenRatio == null ? "token_samples_missing" : tokenRatio > 1.5 ? "token_budget" : "ready";
        return new(offline, offline, reason == "ready", reason, required, normal.Length, complex.Length, conversations,
            normalP95, complexP95, failureRate, flag?.UpdatedAt, admissionRate, tokenRatio is { } ratio && double.IsFinite(ratio) ? ratio : null);
    }

    private static long? ReadUsage(string? json)
    {
        if (string.IsNullOrWhiteSpace(json)) return null;
        try
        {
            using var document = JsonDocument.Parse(json);
            return document.RootElement.TryGetProperty("measured", out var measured) && measured.ValueKind == JsonValueKind.True
                && document.RootElement.TryGetProperty("tokens", out var tokens) && tokens.TryGetInt64(out var count) && count >= 0 ? count : null;
        }
        catch (JsonException) { return null; }
    }

    public async Task EmergencyRollbackAsync(string reason, CancellationToken ct = default)
    {
        await using var transaction = await db.Database.BeginTransactionAsync(ct);
        if (db.Database.ProviderName?.Contains("Npgsql", StringComparison.Ordinal) == true)
            await db.Database.ExecuteSqlRawAsync("SELECT pg_advisory_xact_lock(79130562234)", ct);
        var row = await db.FeatureFlags.SingleOrDefaultAsync(x => x.FlagKey == KillFlag, ct);
        if (row == null) { row = new FeatureFlag { FlagKey = KillFlag }; db.FeatureFlags.Add(row); }
        row.IsEnabled = true; row.RolloutPercent = 100; row.UpdatedAt = DateTime.UtcNow; row.UpdatedBy = null;
        row.Description = "Automatic Assistant V3 rollback: " + reason;
        await db.SaveChangesAsync(ct);
        await transaction.CommitAsync(ct);
    }

    public static bool SelectV3(Guid conversationId, AssistantRolloutOptions options)
    {
        if (!options.Enabled || options.KillSwitch || options.RolloutPercent <= 0) return false;
        if (options.RolloutPercent >= 100) return true;
        var hash = SHA256.HashData(conversationId.ToByteArray());
        return BinaryPrimitives.ReadUInt32BigEndian(hash) % 10000 < options.RolloutPercent * 100;
    }

    public async Task<AssistantRuntimeMetrics> MetricsAsync(int windowMinutes = 60, CancellationToken ct = default)
    {
        windowMinutes = Math.Clamp(windowMinutes, 1, 1440);
        var start = DateTime.UtcNow.AddMinutes(-windowMinutes);
        var rows = await db.AssistantOperationReceipts.AsNoTracking().Where(x => (x.Kind == "turn" || x.Kind == "admission_rejected") && x.AcceptedAt >= start)
            .Select(x => new { x.Kind, x.Status, x.AcceptedAt, x.CompletedAt, x.WorkClass, x.ErrorCode }).ToListAsync(ct);
        var admitted = rows.Where(x => x.Kind == "turn" && x.ErrorCode is not ("AI_QUEUE_BUSY" or "AI_QUEUE_DEADLINE_EXCEEDED" or "queue_busy" or "queue_deadline_exceeded")).ToArray();
        var terminal = admitted.Where(x => x.Status is "Completed" or "Failed" or "Cancelled").Where(x => x.CompletedAt.HasValue && x.CompletedAt.Value >= x.AcceptedAt)
            .Select(x => new { x.WorkClass, Latency = (x.CompletedAt!.Value - x.AcceptedAt).TotalMilliseconds }).ToList();
        var normal = terminal.Where(x => x.WorkClass is not ("complex" or "small_talk" or "smalltalk")).Select(x => x.Latency).ToArray();
        var complex = terminal.Where(x => x.WorkClass == "complex").Select(x => x.Latency).ToArray();
        var small = terminal.Where(x => x.WorkClass is "small_talk" or "smalltalk").Select(x => x.Latency).ToArray();
        var rejected = rows.Count(x => x.Kind == "admission_rejected" || x.ErrorCode is "AI_QUEUE_BUSY" or "AI_QUEUE_DEADLINE_EXCEEDED" or "queue_busy" or "queue_deadline_exceeded");
        return new(windowMinutes, admitted.Length, admitted.Count(x => x.Status == "Completed"), admitted.Count(x => x.Status == "Failed"),
            admitted.Count(x => x.Status is "Accepted" or "Queued"), admitted.Count(x => x.Status == "Committed"),
            P95(normal), P95(complex), P95(small), rejected, await GetAsync(ct), normal.Length, complex.Length, small.Length);
    }

    public static double? P95(IEnumerable<double> values, int minimumSamples = 20)
    {
        var ordered = values.Where(double.IsFinite).Where(x => x >= 0).Order().ToArray();
        return ordered.Length < Math.Max(1, minimumSamples) ? null : ordered[Math.Max(0, (int)Math.Ceiling(ordered.Length * .95) - 1)];
    }
}
