using System.Globalization;
using System.Text;
using System.Text.RegularExpressions;

namespace MoveVN.Application.Common.Helpers;

/// <summary>
/// Trích ngày hết hạn từ các dòng text OCR đã lưu (rawText) của GPLX.
/// Dùng cho backfill dữ liệu cũ; logic tương đương parser phía Python.
/// </summary>
public static class DriverLicenseExpiryExtractor
{
    private const string LabelPattern =
        @"(?:co\s*gia\s*tri\s*den|gia\s*tri\s*den|han\s*den|ngay\s*het\s*han|het\s*han|han\s*su\s*dung|expiration\s*date|date\s*of\s*expiry|expiry|expires|valid\s*until)";

    private static readonly Regex DayFirstWithLabel = new(
        LabelPattern + @"\s*[:\-]?\s*(?:ngay\s*)?(?<day>\d{1,2})\s*[/.\-]\s*(?<month>\d{1,2})\s*[/.\-]\s*(?<year>\d{4})",
        RegexOptions.IgnoreCase | RegexOptions.Compiled);

    private static readonly Regex YearFirstWithLabel = new(
        LabelPattern + @"\s*[:\-]?\s*(?:ngay\s*)?(?<year>\d{4})\s*[/.\-]\s*(?<month>\d{1,2})\s*[/.\-]\s*(?<day>\d{1,2})",
        RegexOptions.IgnoreCase | RegexOptions.Compiled);

    private static readonly string[] UnlimitedMarkers =
    [
        "khong thoi han",
        "khong co thoi han",
        "vo thoi han",
        "khong gioi han",
        "unlimited",
    ];

    public static (DateOnly? Date, string? Status) Extract(IEnumerable<string>? lines)
    {
        if (lines is null)
        {
            return (null, null);
        }

        var folded = Fold(string.Join("\n", lines.Where(line => !string.IsNullOrWhiteSpace(line))));
        if (string.IsNullOrWhiteSpace(folded))
        {
            return (null, null);
        }

        foreach (var pattern in new[] { DayFirstWithLabel, YearFirstWithLabel })
        {
            var match = pattern.Match(folded);
            if (!match.Success)
            {
                continue;
            }

            if (TryCreate(match.Groups["year"].Value, match.Groups["month"].Value, match.Groups["day"].Value, out var date))
            {
                return (date, "FixedDate");
            }
        }

        if (UnlimitedMarkers.Any(marker => folded.Contains(marker, StringComparison.Ordinal)))
        {
            return (null, "Unlimited");
        }

        return (null, null);
    }

    private static string Fold(string value)
    {
        var lowered = value.ToLowerInvariant().Replace("đ", "d");
        var decomposed = lowered.Normalize(NormalizationForm.FormD);
        var builder = new StringBuilder(decomposed.Length);
        foreach (var ch in decomposed)
        {
            if (CharUnicodeInfo.GetUnicodeCategory(ch) != UnicodeCategory.NonSpacingMark)
            {
                builder.Append(ch);
            }
        }

        return Regex.Replace(builder.ToString(), @"\s+", " ").Trim();
    }

    private static bool TryCreate(string year, string month, string day, out DateOnly value)
    {
        value = default;
        if (!int.TryParse(year, NumberStyles.Integer, CultureInfo.InvariantCulture, out var y)
            || !int.TryParse(month, NumberStyles.Integer, CultureInfo.InvariantCulture, out var m)
            || !int.TryParse(day, NumberStyles.Integer, CultureInfo.InvariantCulture, out var d))
        {
            return false;
        }

        try
        {
            value = new DateOnly(y, m, d);
            return true;
        }
        catch (ArgumentOutOfRangeException)
        {
            return false;
        }
    }
}
