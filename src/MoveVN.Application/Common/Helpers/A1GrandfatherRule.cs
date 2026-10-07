using System.Globalization;
using System.Text.RegularExpressions;

namespace MoveVN.Application.Common.Helpers;

/// <summary>
/// Luật chuyển tiếp GPLX hạng A1 (Luật TTATGTĐB 2024, hiệu lực 01/01/2025):
/// bằng A1 cấp trước 01/01/2025 vẫn được lái mô tô 2 bánh 50cm³ đến dưới 175cm³,
/// trong khi A1 cấp từ 2025 chỉ lái đến 125cm³ (xe trên 125cm³ yêu cầu hạng A).
/// Hệ thống chỉ lưu chuỗi hạng ("A1") nên cần thêm ngày cấp + dung tích xe để xét.
/// </summary>
public static class A1GrandfatherRule
{
    /// <summary>Bằng cấp trước mốc này giữ quyền cũ (đến dưới 175cm³).</summary>
    public static readonly DateOnly CutoffDate = new(2025, 1, 1);

    /// <summary>Trần dung tích xe mà A1 cũ được lái (exclusive).</summary>
    public const int MaxEngineCcExclusive = 175;

    /// <summary>
    /// Bằng A1 giấy cũ / A1_LEGACY mặc định là bằng cũ (không cần ngày cấp).
    /// Bằng "A1" cần ngày cấp trước CutoffDate HOẶC hạn "Unlimited"
    /// (bằng không thời hạn chỉ có ở bằng cấp trước 2025).
    /// </summary>
    public static bool IsEligible(string? heldLicenseClass, DateOnly? issueDate, string? requiredCode, int? engineCc)
        => IsEligible(heldLicenseClass, issueDate, null, requiredCode, engineCc);

    public static bool IsEligible(
        string? heldLicenseClass,
        DateOnly? issueDate,
        string? expiryStatus,
        string? requiredCode,
        int? engineCc)
    {
        if (!string.Equals(requiredCode?.Trim(), "A", StringComparison.OrdinalIgnoreCase))
        {
            return false;
        }

        if (engineCc is null or >= MaxEngineCcExclusive)
        {
            return false;
        }

        var raw = DriverLicenseClassCodes.Extract(heldLicenseClass)
            .ToHashSet(StringComparer.OrdinalIgnoreCase);
        if (raw.Count == 0)
        {
            return false;
        }

        // Xét mã gốc ghi trên bằng (KHÔNG mở rộng alias): "A1" mở rộng sẵn
        // thành A1_LEGACY nên nếu dùng tập mở rộng sẽ không phân biệt được
        // bằng mới (cần ngày cấp) với bằng cũ (mặc định được).
        if (raw.Contains("A"))
        {
            return true;
        }

        if (raw.Contains("A1_LEGACY") || raw.Contains("A1_CŨ"))
        {
            return true;
        }

        if (!raw.Contains("A1"))
        {
            return false;
        }

        if (issueDate.HasValue && issueDate.Value < CutoffDate)
        {
            return true;
        }

        return string.Equals(expiryStatus?.Trim(), "Unlimited", StringComparison.OrdinalIgnoreCase);
    }

    /// <summary>Parse ngày cấp từ OCR/nhập tay (dd/MM/yyyy, yyyy-MM-dd, ...).</summary>
    public static DateOnly? ParseIssueDate(string? raw)
    {
        if (string.IsNullOrWhiteSpace(raw))
        {
            return null;
        }

        var text = raw.Trim();
        if (DateOnly.TryParseExact(text,
                ["dd/MM/yyyy", "d/M/yyyy", "dd-MM-yyyy", "d-M-yyyy", "yyyy-MM-dd", "yyyy/MM/dd", "MM/yyyy", "MM-yyyy"],
                CultureInfo.InvariantCulture, DateTimeStyles.None, out var parsed))
        {
            return parsed;
        }

        return null;
    }

    /// <summary>Parse dung tích từ EngineCapacity ("150cc", "174cc", "Electric 7kW" → null).</summary>
    public static int? ParseEngineCc(string? engineCapacity)
    {
        if (string.IsNullOrWhiteSpace(engineCapacity))
        {
            return null;
        }

        var match = Regex.Match(engineCapacity, @"(\d+(?:[.,]\d+)?)\s*cc", RegexOptions.IgnoreCase);
        if (!match.Success)
        {
            return null;
        }

        var number = match.Groups[1].Value.Replace(',', '.');
        if (!double.TryParse(number, NumberStyles.Any, CultureInfo.InvariantCulture, out var cc))
        {
            return null;
        }

        return (int)Math.Round(cc);
    }
}
