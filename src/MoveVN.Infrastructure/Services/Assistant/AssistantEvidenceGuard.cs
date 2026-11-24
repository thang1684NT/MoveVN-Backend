using MoveVN.Application.Modules.Assistant;
using System.Text.RegularExpressions;
using System.Text.Json;

namespace MoveVN.Infrastructure.Services.Assistant;

public static class AssistantEvidenceGuard
{
    public static bool LookupUnavailable(AssistantToolResult fact) => fact.Data.ValueKind == JsonValueKind.Object
        && fact.Data.TryGetProperty("lookupStatus", out var status) && status.ValueKind == JsonValueKind.String && status.GetString() == "unavailable";

    public static bool NeedsVerification(string content) => Regex.IsMatch(AssistantInputPolicy.Fold(content),
        @"\b(?:phi|coc|huy|hoan\s+(?:tien|coc|phi|tra)|boi thuong|giay|bang lai|tuoi|refund(?:s|ed)?|deposit(?:s)?|cancel(?:lation|led|ed)?|fees?|charges?|licen[cs]es?|documents?|passport|idp|foreign licence|international driving permit|eligible|eligibility|minimum age|years? old|reside|residency|requirements?|required|permitted|allowed)\b",
        RegexOptions.None, TimeSpan.FromMilliseconds(100));

    public static async Task<bool> VerifyAsync(IAssistantAiClient? legacy, IAssistantAgentClient? agent,
        string content, IReadOnlyList<AssistantSource> sources, CancellationToken ct, bool requireVerification = false)
    {
        if (string.IsNullOrWhiteSpace(content) || !requireVerification && !NeedsVerification(content)) return true;
        if (sources.Count == 0) return false;
        var client = legacy as IAssistantEvidenceVerifier ?? agent as IAssistantEvidenceVerifier;
        if (client == null) return false;
        using var budget = AssistantTurnExecution.Current?.Budget(ct, 3, 5) ?? CancellationTokenSource.CreateLinkedTokenSource(ct);
        budget.CancelAfter(TimeSpan.FromSeconds(3));
        try
        {
            var result = await client.VerifyAsync(content, sources, budget.Token);
            return result.Supported && result.ReasonCode == "SUPPORTED";
        }
        catch (AssistantProviderException) { return false; }
        catch (OperationCanceledException) when (!ct.IsCancellationRequested) { return false; }
    }

    public static AssistantAnswer VerifiedExcerpts(IReadOnlyList<AssistantSource> sources, IReadOnlyList<AssistantToolResult> cards) =>
        new(sources.Count > 0
            ? "Mình đã tìm được nguồn chính sách liên quan, nhưng chưa xác minh đủ phần diễn giải. Bạn xem nguồn bên dưới hoặc nhờ nhân viên giải thích giúp nhé."
            : "Mình chưa có nguồn chính sách đã xác minh cho nội dung này. Bạn có thể xem thông tin xe bên dưới hoặc nhờ nhân viên kiểm tra giúp nhé.",
            sources, cards, [new("RequestHandoff")]) { Outcome = "partial", ReasonCode = "POLICY_UNVERIFIED", PolicyVerified = true };
}
