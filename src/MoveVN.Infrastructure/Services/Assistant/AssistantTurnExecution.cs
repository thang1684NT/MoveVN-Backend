using System.Diagnostics;

namespace MoveVN.Infrastructure.Services.Assistant;

public sealed class AssistantTurnExecution : IDisposable
{
    private static readonly AsyncLocal<AssistantTurnExecution?> ambient = new();
    private readonly AssistantTurnExecution? previous;
    private readonly long monotonicDeadline;
    private readonly long reasoningDeadline;
    public static AssistantTurnExecution? Current => ambient.Value;
    public Guid MessageId { get; }
    public Guid ConversationId { get; }
    public long UserId { get; }
    public Guid AttemptId { get; }
    public long TurnSequence { get; }
    public DateTime AcceptedAt { get; }
    public DateTime DeadlineAt { get; }
    public int StateVersion { get; private set; }
    public int? DraftVersion { get; private set; }
    public long RequiredProjectionSequence { get; }
    public string LatestMessage { get; set; } = "";
    public string ReplyLocale { get; set; } = "vi";
    public bool ContextLimited { get; set; }
    public object? StateContext { get; set; }
    public string WorkClass { get; set; } = "business";
    public bool IsV3 { get; set; }
    public bool BookingRequested { get; set; }
    public Guid? UnderstoodSearchMessageId { get; set; }
    public bool V3Disabled { get; set; }
    public long Tokens { get; private set; }
    public int UsageResponses { get; private set; }
    public bool UsageComplete { get; private set; }
    public int ModelCalls { get; private set; }
    public bool ModelCallsComplete { get; private set; } = true;
    public int RemainingModelCalls => Math.Max(0, (IsV3 ? 8 : 6) - ModelCalls);
    public void RecordUsage(long tokens, bool complete)
    {
        UsageComplete = UsageResponses == 0 ? complete : UsageComplete && complete;
        UsageResponses++; Tokens += Math.Max(0, tokens);
    }
    public void RecordUsage(HttpResponseMessage response, int allocatedCalls = 0)
    {
        var knownCalls = response.Headers.TryGetValues("X-Assistant-Model-Calls", out var calls)
            && calls.Count() == 1 && int.TryParse(calls.First(), out var count) && count is >= 0 and <= 8;
        if (knownCalls) ModelCalls += int.Parse(calls!.First(), System.Globalization.CultureInfo.InvariantCulture);
        // Compatibility with an older Python server: at least one call was
        // possible, but its exact count remains explicitly unmeasured.
        else { ModelCalls += Math.Min(1, Math.Max(0, allocatedCalls)); ModelCallsComplete = false; }
        long tokens = 0;
        var valid = response.Headers.TryGetValues("X-Assistant-Tokens", out var values)
            && values.Count() == 1 && long.TryParse(values.First(), System.Globalization.NumberStyles.None,
                System.Globalization.CultureInfo.InvariantCulture, out tokens) && tokens >= 0;
        var complete = response.Headers.TryGetValues("X-Assistant-Usage-Complete", out var completeness)
            && completeness.Count() == 1 && completeness.First() == "true";
        RecordUsage(valid ? tokens : 0, valid && complete);
    }
    public void RecordUnknownCalls(int allocatedCalls)
    {
        ModelCalls += Math.Max(0, allocatedCalls); ModelCallsComplete = false;
    }
    public int RemainingMs => Math.Max(0, (int)Math.Min(60000, (monotonicDeadline - Stopwatch.GetTimestamp()) * 1000d / Stopwatch.Frequency));
    public int ReasoningRemainingMs => Math.Max(0, (int)Math.Min(40000, (reasoningDeadline - Stopwatch.GetTimestamp()) * 1000d / Stopwatch.Frequency));

    public AssistantTurnExecution(Guid messageId, Guid conversationId, long userId, Guid attemptId,
        long turnSequence, DateTime acceptedAt, DateTime deadlineAt, int stateVersion, int? draftVersion, long requiredProjectionSequence)
    {
        MessageId = messageId; ConversationId = conversationId; UserId = userId; AttemptId = attemptId;
        TurnSequence = turnSequence; AcceptedAt = acceptedAt; DeadlineAt = deadlineAt;
        StateVersion = stateVersion; DraftVersion = draftVersion; RequiredProjectionSequence = requiredProjectionSequence;
        monotonicDeadline = Stopwatch.GetTimestamp() + (long)(Math.Max(0, Math.Min(60000, (deadlineAt - DateTime.UtcNow).TotalMilliseconds)) / 1000 * Stopwatch.Frequency);
        reasoningDeadline = Math.Min(monotonicDeadline - 18L * Stopwatch.Frequency, Stopwatch.GetTimestamp() + 40L * Stopwatch.Frequency);
        previous = ambient.Value; ambient.Value = this;
    }
    public void AdvanceStateVersion(int value) => StateVersion = value;
    public void AdvanceDraftVersion(int value) => DraftVersion = value;
    public CancellationTokenSource Budget(CancellationToken ct, double capSeconds, double reserveSeconds = 0)
    {
        var source = CancellationTokenSource.CreateLinkedTokenSource(ct);
        var remaining = reserveSeconds >= 18 ? ReasoningRemainingMs : RemainingMs - reserveSeconds * 1000;
        source.CancelAfter(TimeSpan.FromMilliseconds(Math.Max(0, Math.Min(capSeconds * 1000, remaining))));
        return source;
    }
    public void Dispose() => ambient.Value = previous;
}
