using System.Globalization;
using System.Text;
using System.Text.RegularExpressions;
using MoveVN.Application.Modules.Assistant;

namespace MoveVN.Infrastructure.Services.Assistant;

public static class AssistantInputPolicy
{
    public static string Normalize(string value)
    {
        string text;
        try { text = value.Normalize(NormalizationForm.FormC); }
        catch (ArgumentException)
        {
            throw new MoveVN.Application.Common.Exceptions.ValidationException(["Nội dung chứa ký tự Unicode không hợp lệ."]);
        }
        text = text.Replace("\r\n", "\n").Replace('\r', '\n');
        return new string(text.Where(c => (!char.IsControl(c) || c is '\n' or '\t')
            && c != '\u200b' && c is not (>= '\u202a' and <= '\u202e')
            && c is not (>= '\u2066' and <= '\u2069')).ToArray()).Trim();
    }

    public static string Fold(string value) => new(value.ToLowerInvariant().Replace('đ', 'd').Normalize(NormalizationForm.FormD)
        .Where(c => CharUnicodeInfo.GetUnicodeCategory(c) != UnicodeCategory.NonSpacingMark).ToArray());

    public static AssistantAnswer? SmallTalk(string value)
    {
        var text = Regex.Replace(Fold(Normalize(value)), "[^a-z0-9\\s]", " ", RegexOptions.None, TimeSpan.FromMilliseconds(50));
        text = Regex.Replace(text, "\\s+", " ", RegexOptions.None, TimeSpan.FromMilliseconds(50)).Trim();
        var hello = Regex.IsMatch(text, "^(?:(?:xin )?chao|hello|hi|hey|alo)(?: (?:ban|anh|chi|em|movevn))?(?: (?:lai|lan nua|again))?(?: (?:a|nhe|nha))?$", RegexOptions.None, TimeSpan.FromMilliseconds(50));
        var thanks = Regex.IsMatch(text, "^(?:cam on(?: ban)?(?: nhieu)?|thank you(?: very much)?|thanks|thank)(?: (?:a|nhe|nha))?$", RegexOptions.None, TimeSpan.FromMilliseconds(50));
        var capabilities = Regex.IsMatch(text,
            @"^(?:(?:hello|hi|hey|chao ban) )?(?:how can you help(?: me)?|what can you do|what can you help me with|ban (?:co the )?giup (?:gi|duoc gi)(?: cho (?:toi|minh))?|ban lam duoc gi)$",
            RegexOptions.None, TimeSpan.FromMilliseconds(50));
        if (!hello && !thanks && !capabilities) return null;
        var content = thanks
            ? "Rất vui được hỗ trợ bạn! Bạn cần tìm xe hay hỗ trợ thêm về chuyến thuê nào nhé?"
            : "Chào bạn! Mình có thể giúp tìm xe, xem đơn thuê hoặc giải đáp chính sách MoveVN. Bạn cần hỗ trợ gì nhé?";
        return AssistantOutputLocalization.Apply(new(content, [], [], []) { Outcome = "small_talk", QuickReplies = ["Tìm xe thuê", "Xem đơn của tôi", "Gặp nhân viên"] }, AssistantLanguage.Current);
    }

    public static string Redact(string text)
    {
        text = Regex.Replace(text, @"(?i)\b(?:bearer\s+)[a-z0-9._~+/=-]+", "[secret]", RegexOptions.None, TimeSpan.FromMilliseconds(100));
        text = Regex.Replace(text, @"(?i)(?:password|api[_-]?key|token|secret)\s*[:=]\s*[^\s;,]+", "[secret]", RegexOptions.None, TimeSpan.FromMilliseconds(100));
        text = Regex.Replace(text, @"[A-Za-z0-9._%+-]+@[A-Za-z0-9.-]+\.[A-Za-z]{2,}", "[email]", RegexOptions.None, TimeSpan.FromMilliseconds(100));
        text = Regex.Replace(text, @"(?<!\d)(?:\+84|0)(?:3|5|7|8|9)(?:[ .-]?\d){8}(?!\d)|(?<!\d)\d{12}(?!\d)", "[private identifier]", RegexOptions.None, TimeSpan.FromMilliseconds(100));
        return text;
    }
}

public static class AssistantAdmissionPolicy
{
    public static TimeSpan Estimate(string workClass, IEnumerable<TimeSpan> samples)
    {
        var ordered = samples.TakeLast(100).Select(x => x.TotalSeconds).Order().ToArray();
        if (ordered.Length < 30) return TimeSpan.FromSeconds(workClass == "small_talk" ? 3 : 35);
        var p95 = ordered[Math.Min(ordered.Length - 1, (int)Math.Ceiling(ordered.Length * .95) - 1)];
        return TimeSpan.FromSeconds(workClass == "small_talk" ? Math.Clamp(p95, 1, 5) : Math.Clamp(p95, 20, 55));
    }
    public static bool CanAdmit(TimeSpan wait, TimeSpan service) => wait + service + TimeSpan.FromSeconds(5) <= TimeSpan.FromSeconds(60);
}
