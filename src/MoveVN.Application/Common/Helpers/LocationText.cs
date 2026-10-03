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
        return Regex.Replace(text, @"^(thanh pho|tinh|tp|phuong|quan|huyen|thi xa|xa)\s+", "");
    }

    public static bool Matches(string value, string normalizedFilter) =>
        normalizedFilter.Length == 0 || Normalize(value).Contains(normalizedFilter, StringComparison.Ordinal);
}
