using System.Globalization;
using System.Text.RegularExpressions;

namespace MoveVN.Application.Common.Helpers;

/// <summary>
/// Parse ngày trên giấy tờ (GPLX, đăng ký xe, CCCD...) từ OCR hoặc staff nhập tay.
/// Hỗ trợ dd/MM/yyyy, dd-MM-yyyy, dd.MM.yyyy và dạng ISO yyyy-MM-dd / yyyy/MM/dd.
/// Trả null với chuỗi không phải ngày (vd "Không thời hạn").
/// </summary>
public static class DocumentDateParser
{
    private static readonly string[] Formats =
    [
        "dd/MM/yyyy", "d/M/yyyy",
        "dd-MM-yyyy", "d-M-yyyy",
        "dd.MM.yyyy", "d.M.yyyy",
        "yyyy-MM-dd", "yyyy/MM/dd", "yyyy.MM.dd",
    ];

    private static readonly Regex DayFirstPattern = new(
        @"\b(?<day>\d{1,2})\s*[/.\-]\s*(?<month>\d{1,2})\s*[/.\-]\s*(?<year>\d{4})\b",
        RegexOptions.Compiled);

    private static readonly Regex YearFirstPattern = new(
        @"\b(?<year>\d{4})\s*[/.\-]\s*(?<month>\d{1,2})\s*[/.\-]\s*(?<day>\d{1,2})\b",
        RegexOptions.Compiled);

    public static DateOnly? Parse(string? raw)
    {
        if (string.IsNullOrWhiteSpace(raw))
        {
            return null;
        }

        var text = raw.Trim();
        if (DateOnly.TryParseExact(text, Formats, CultureInfo.InvariantCulture, DateTimeStyles.None, out var exact))
        {
            return exact;
        }

        var dayFirst = DayFirstPattern.Match(text);
        if (dayFirst.Success
            && TryCreate(dayFirst.Groups["year"].Value, dayFirst.Groups["month"].Value, dayFirst.Groups["day"].Value, out var parsed))
        {
            return parsed;
        }

        var yearFirst = YearFirstPattern.Match(text);
        if (yearFirst.Success
            && TryCreate(yearFirst.Groups["year"].Value, yearFirst.Groups["month"].Value, yearFirst.Groups["day"].Value, out parsed))
        {
            return parsed;
        }

        return null;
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

        if (y is < 1900 or > 2200)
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
