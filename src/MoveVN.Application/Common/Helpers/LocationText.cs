using System.Globalization;
using System.Text;
using System.Text.RegularExpressions;

namespace MoveVN.Application.Common.Helpers;

public static class LocationText
{
    // Normalize location fields against the catalog, not customer sentences or intents.
    public static string Normalize(string? value)
    {
        var text = new string((value ?? "").ToLowerInvariant().Replace('đ', 'd')
            .Normalize(NormalizationForm.FormD)
            .Where(c => CharUnicodeInfo.GetUnicodeCategory(c) != UnicodeCategory.NonSpacingMark).ToArray());
        text = Regex.Replace(text, @"[\s.,-]+", " ").Trim();
        text = Regex.Replace(text, @"^(thanh pho|tinh|tp|phuong|quan|huyen|thi xa|xa|p|q)\s+", "");
        text = Regex.Replace(text, @"^[pq](?=\d)", "");
        return text switch { "hcm" or "hcmc" or "tphcm" or "sai gon" or "saigon" => "ho chi minh", "hn" or "hanoi" => "ha noi", "danang" => "da nang", _ => text };
    }

    public static bool Matches(string value, string normalizedFilter)
    {
        if (normalizedFilter.Length == 0) return true;
        var normalized = Normalize(value);
        return Regex.IsMatch(normalized, @"(?:^|\s)" + Regex.Escape(normalizedFilter) + @"(?:$|\s)")
            || normalized.Replace(" ", "") == normalizedFilter.Replace(" ", "");
    }
}
