using System.Globalization;
using System.Text.RegularExpressions;

namespace MoveVN.Infrastructure.Services.Assistant;

/// <summary>Independent normalization of a user's literal evidence, shared by both languages.</summary>
public static class AssistantNaturalInput
{
    private static readonly Dictionary<string, int> Numbers = new() {
        ["one"] = 1, ["two"] = 2, ["three"] = 3, ["four"] = 4, ["five"] = 5, ["six"] = 6,
        ["seven"] = 7, ["eight"] = 8, ["nine"] = 9, ["ten"] = 10, ["eleven"] = 11, ["twelve"] = 12 };
    private const string Months = "jan(?:uary)?|feb(?:ruary)?|mar(?:ch)?|apr(?:il)?|may|jun(?:e)?|jul(?:y)?|aug(?:ust)?|sep(?:t(?:ember)?)?|oct(?:ober)?|nov(?:ember)?|dec(?:ember)?";
    public static string Normalize(string content)
    {
        var text = AssistantInputPolicy.Fold(AssistantInputPolicy.Normalize(content));
        return Regex.Replace(text, @"\b(?:" + string.Join('|', Numbers.Keys) + @")\b", match => Numbers[match.Value].ToString(CultureInfo.InvariantCulture));
    }
    public static bool AmbiguousSlashes(string text, string locale) => locale != "vi" && Regex.Matches(text, @"(?<!\d)(\d{1,2})/(\d{1,2})(?:/\d{4})?(?!\d)")
            .Any(match => int.Parse(match.Groups[1].Value) <= 12 && int.Parse(match.Groups[2].Value) <= 12
                && int.Parse(match.Groups[1].Value) != int.Parse(match.Groups[2].Value));

    public static bool MinimumBudget(string text)
    {
        // Bind the bound to a monetary amount; "from Hanoi" and "from 2030-12-05"
        // describe location/dates and cannot turn a budget ceiling into a floor.
        const string amount = @"\d+(?:[.,]\d+)*\s*(?:trieu|million|thousand|tr|k|nghin|ngan|vnd|dong|d|₫)(?=$|[\s.,!?/])";
        if (Regex.IsMatch(text, @"\b(?:under|below|maximum|max|up to|at most|duoi|toi da|khong qua)\s*(?:budget\s*(?:of\s*)?)?" + amount)) return false;
        return Regex.IsMatch(text, @"\b(?:at least|minimum|from|toi thieu|it nhat|tu)\s*(?:(?:budget|of|gia|ngan sach)\s*){0,2}" + amount);
    }

    public static List<DateOnly> Dates(string text, DateOnly today, string locale, out bool relative)
    {
        relative = false;
        if (AmbiguousSlashes(text, locale)) return [];
        var result = new List<(int Index, DateOnly Date)>();
        foreach (Match match in Regex.Matches(text, @"(?<!\d)\d{4}-\d{2}-\d{2}(?!\d)"))
            if (DateOnly.TryParseExact(match.Value, "yyyy-MM-dd", CultureInfo.InvariantCulture, DateTimeStyles.None, out var date)) result.Add((match.Index, date));
        foreach (var pattern in new[] { $@"\b(?<day>\d{{1,2}})(?:st|nd|rd|th)?\s+(?<month>{Months})(?:\s*,?\s*(?<year>\d{{4}}))?\b", $@"\b(?<month>{Months})\s+(?<day>\d{{1,2}})(?:st|nd|rd|th)?(?:\s*,?\s*(?<year>\d{{4}}))?\b" })
            foreach (Match match in Regex.Matches(text, pattern))
            {
                var month = DateTime.ParseExact(match.Groups["month"].Value[..3], "MMM", CultureInfo.InvariantCulture).Month;
                var day = int.Parse(match.Groups["day"].Value);
                var year = match.Groups["year"].Success ? int.Parse(match.Groups["year"].Value) : today.Year;
                if (year is >= 1 and <= 9999 && day >= 1 && day <= DateTime.DaysInMonth(year, month))
                {
                    var date = new DateOnly(year, month, day);
                    if (!match.Groups["year"].Success && date < today && year < 9999) date = date.AddYears(1);
                    result.Add((match.Index, date));
                }
            }
        if (result.Count > 0) return result.OrderBy(item => item.Index).Select(item => item.Date).Distinct().ToList();
        // Weekend boundaries depend on the customer's intent; keep proposals inactive until clarified.
        if (Regex.IsMatch(text, @"\b(?:weekend|cuoi tuan)\b")) return [];
        var duration = Regex.Match(text, @"\b(?:for|trong)\s+(\d{1,2})\s*(?:days?|ngay)\b");
        if (duration.Success && Regex.IsMatch(text, @"\b(?:tomorrow|mai)\b") && int.TryParse(duration.Groups[1].Value, out var days) && days > 0)
        {
            relative = true;
            return [today.AddDays(1), today.AddDays(1 + days)];
        }
        return [];
    }

    public static bool MentionsClock(string text, int hour, int minute)
    {
        foreach (Match match in Regex.Matches(text, @"(?<!\d)(\d{1,2})(?::(\d{2}))?\s*(am|pm)\b"))
        {
            var twelveHour = int.Parse(match.Groups[1].Value);
            var minutes = match.Groups[2].Success ? int.Parse(match.Groups[2].Value) : 0;
            if (twelveHour is < 1 or > 12 || minutes > 59) continue;
            var clockHour = twelveHour % 12 + (match.Groups[3].Value == "pm" ? 12 : 0);
            if (clockHour == hour && minutes == minute) return true;
        }
        return false;
    }

    public static int Ordinal(string text)
    {
        var names = new[] { "first", "second", "third", "fourth", "fifth", "sixth", "seventh", "eighth", "ninth", "tenth" };
        var match = Regex.Match(text,
            @"\b(?:(?<!nhan )(?<!tra )(?<!giao )(?:xe|chiec|car|vehicle)\s+(?:thu\s+(?<index>nhat|hai|ba|\d{1,2})|(?:so\s+)?(?<index>\d{1,2}|dau tien))" +
            @"|(?:(?<index>\d{1,2})(?:st|nd|rd|th)|(?<index>" + string.Join('|', names) + @"))\s+(?:car|vehicle|one|1))\b" +
            @"(?![\s-]*(?:cho|ghe|seats?|seaters?|nguoi|people|passengers?|ngay|days?|gio|hours?)\b|[/:]\d)",
            RegexOptions.None, TimeSpan.FromMilliseconds(100));
        if (!match.Success) return 0;
        var token = match.Groups["index"].Value;
        if (int.TryParse(token, out var value)) return value is >= 1 and <= 20 ? value : 0;
        return token switch { "dau tien" or "nhat" => 1, "hai" => 2, "ba" => 3, _ => Array.IndexOf(names, token) + 1 };
    }
    public static bool RejectsTransmission(string text, string? value)
    {
        var term = AssistantInputPolicy.Fold(value ?? "") switch { "automatic" or "at" => @"automatic|tu dong|(?:transmission|hop so)\s+at", "manual" or "mt" => "manual|mt|so san", _ => null };
        return term != null && Regex.IsMatch(AssistantInputPolicy.Fold(text), @"\b(?:not|no|without|dont|don't|do not|khong|dung)\s+(?:(?:want|need|show|me|an?|car|cars|xe|so|can|muon|chon|hien|thi)\s+){0,4}(?:" + term + @")\b");
    }
}
