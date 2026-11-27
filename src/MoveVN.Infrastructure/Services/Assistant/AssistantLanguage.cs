using System.Text.RegularExpressions;
using MoveVN.Application.Modules.Assistant;

namespace MoveVN.Infrastructure.Services.Assistant;

/// <summary>Language is presentation metadata, never business authorization.</summary>
public static class AssistantLanguage
{
    public static string Current => AssistantTurnExecution.Current?.ReplyLocale ?? "vi";
    public static string Resolve(string content, string? previous = null, string? uiLocale = null)
    {
        var text = AssistantInputPolicy.Fold(content);
        if (SwitchesTo(text, "tieng anh", "english")) return "en";
        if (SwitchesTo(text, "tieng viet", "vietnamese")) return "vi";
        var english = Regex.Matches(text, @"\b(?:hello|hi|thanks|thank|please|want|need|looking|rent|rental|car|cars|seats?|automatic|manual|what|which|where|when|how|can|could|would|pickup|return|tomorrow|cheaper|cheapest|book|booking|documents|license|passport|weekend|budget|day|days|comfortable|spacious|luggage|economical|quieter|electric|parking)\b").Count;
        if (Match(text, @"\b(?:can i|can you|do i|do you|is it|are there|i need|i want|i have|my booking|my payment)\b")) english += 2;
        var vietnamese = Regex.Matches(text, @"\b(?:chao|cam on|toi|minh|ban|thue|tim|xe|cho|ngay|nhan|tra|muon|can|dat|giay|bang lai|bao nhieu|cuoi tuan|tu dong|so san)\b").Count;
        if (english > vietnamese && english > 0) return "en";
        if (vietnamese > english && vietnamese > 0) return "vi";
        return previous is "vi" or "en" ? previous : uiLocale is "vi" or "en" ? uiLocale : "vi";
    }
    public static bool IsAmbiguousDateOrCurrency(string content)
        => Ambiguity(content) != null;
    public static string? Ambiguity(string content)
    {
        var text = AssistantInputPolicy.Fold(content);
        if (HasForeignCurrency(text)) return "currency";
        if (Match(text, @"\b(?:weekend|cuoi tuan)\b") && !Match(text, @"\d{4}-\d{2}-\d{2}|\d{1,2}/\d{1,2}|\b(?:january|february|march|april|may|june|july|august|september|october|november|december)\b")) return "weekend";
        return Regex.Matches(text, @"(?<!\d)(\d{1,2})/(\d{1,2})(?:/\d{2,4})?(?!\d)")
                .Any(match => int.Parse(match.Groups[1].Value) <= 12 && int.Parse(match.Groups[2].Value) <= 12
                    && match.Groups[1].Value != match.Groups[2].Value)
                ? "date" : null;
    }
    public static bool HasForeignCurrency(string text) => Match(AssistantInputPolicy.Fold(text), @"[$€£¥]|\b(?:usd|eur|gbp|aud|cad|jpy|cny|rmb|krw|sgd|thb|hkd|inr|chf|dollars?|euros?|pounds?|yen|baht|do la|do my)\b");
    public static string Pick(string vi, string en) => Current == "en" ? en : vi;
    private static bool SwitchesTo(string text, string vietnamese, string english) =>
        Match(text, $@"\b(?:tra loi|noi|chuyen|dung|su dung|giao tiep)(?:\s+(?:cho toi|cho minh|voi toi|voi minh|bang|sang|ngon ngu)){{0,3}}\s+{vietnamese}\b")
        || Match(text, $@"\b(?:reply|respond|answer|speak|switch|talk|use)(?:\s+(?:to me|with me|in|to)){{0,2}}\s+{english}\b")
        || Match(text.Trim(), $@"^(?:{english}|{vietnamese})(?: please| nhe)?[.!?\s]*$");
    private static bool Match(string text, string pattern) => Regex.IsMatch(text, pattern, RegexOptions.None, TimeSpan.FromMilliseconds(50));
}

public static class AssistantHistoryWindow
{
    // Match the strict Python boundaries and keep complete user/assistant pairs before the latest user.
    public static IReadOnlyList<AssistantHistoryItem> Compact(IReadOnlyList<AssistantHistoryItem> history, int maximum = 21)
    {
        var result = history.TakeLast(maximum).ToList();
        while (result.Count > 1 && result[0].Role != "user") result.RemoveAt(0);
        if (result.Count < history.Count && AssistantTurnExecution.Current is { } turn) turn.ContextLimited = true;
        return result;
    }
}
