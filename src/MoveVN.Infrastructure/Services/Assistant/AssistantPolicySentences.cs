using System.Text.RegularExpressions;
using MoveVN.Application.Modules.Assistant;

namespace MoveVN.Infrastructure.Services.Assistant;

public static class AssistantPolicySentences
{
    public static IReadOnlyList<string> Extract(string content, bool citedPolicy = false) => Split(content)
        .Where(sentence => AssistantEvidenceGuard.NeedsVerification(sentence) || citedPolicy && !sentence.Contains("{{", StringComparison.Ordinal)).ToList();
    public static IEnumerable<string> Split(string content) => Regex.Split(content, @"(?<=[.!?\n])\s+(?=[^{}]*(?:\{|$))").Select(sentence => sentence.Trim()).Where(sentence => sentence.Length > 0);
    public static IReadOnlySet<string> NumericSentences(string content, IReadOnlyList<AssistantSource> sources)
    {
        var sourceNumbers = sources.SelectMany(source => Numbers(source.Excerpt)).ToHashSet(StringComparer.Ordinal);
        return Extract(content, true).Where(sentence => !Regex.IsMatch(AssistantInputPolicy.Fold(sentence), @"\b(?:price|total|quote|booking code|booking id|vehicle id|car id|daily rate|gia xe|tong tien|bao gia|ma don|ma xe)\b|\b(?:car|vehicle|booking|xe|don)\s*(?:#|number|no[.]?|id)?\s*\d+")
            && Numbers(sentence).Any() && Numbers(sentence).All(sourceNumbers.Contains)).ToHashSet(StringComparer.Ordinal);
    }
    private static IEnumerable<string> Numbers(string text) => Regex.Matches(Regex.Replace(text, @"\{\{[^{}]+\}\}", ""), @"\d+(?:[.,]\d+)*")
        .Select(match => Regex.Replace(match.Value, "[.,]", ""));
}
