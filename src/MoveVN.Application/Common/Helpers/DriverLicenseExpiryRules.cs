namespace MoveVN.Application.Common.Helpers;

/// <summary>
/// Trạng thái hạn GPLX dùng chung cho API, chặn đặt xe và nhắc hạn.
/// Unknown = chưa đọc được ngày hết hạn; tuyệt đối không chặn đặt xe ở trạng thái này.
/// </summary>
public enum DriverLicenseExpiryState
{
    Unknown = 0,
    Unlimited = 1,
    Valid = 2,
    ExpiringSoon = 3,
    Expired = 4,
}

/// <summary>
/// Luật hạn GPLX (Phase 2): chỉ chặn khi đã hết hạn thật sự.
/// - A1/A/B1 "không thời hạn" → Unlimited, không bao giờ chặn.
/// - Thiếu ngày (Unknown) → chỉ cảnh báo, không chặn.
/// - Còn hạn nhưng ≤ 30 ngày → ExpiringSoon (nhắc hạn, không chặn).
/// </summary>
public static class DriverLicenseExpiryRules
{
    public const int ExpiringSoonDays = 30;

    public static (DateOnly? Date, string? Status) Resolve(string? dateText, string? status, string? licenseClass)
    {
        var date = DocumentDateParser.Parse(dateText);
        if (date.HasValue) return (date, "FixedDate");
        if (string.Equals(status?.Trim(), "Unlimited", StringComparison.OrdinalIgnoreCase)
            || DriverLicenseExpiryExtractor.Extract([dateText ?? string.Empty]).Status == "Unlimited"
            || DriverLicenseClassCodes.Extract(licenseClass).Any(code => code is "A1" or "A" or "B1" or "A1_CŨ"))
            return (null, "Unlimited");
        return (null, null);
    }

    public static DateOnly TodayVietnam()
        => DateOnly.FromDateTime(DateTime.UtcNow.AddHours(7));

    public static DriverLicenseExpiryState Evaluate(
        DateOnly? expiryDate,
        string? expiryStatus,
        DateOnly? today = null)
    {
        if (string.Equals(expiryStatus, "Unlimited", StringComparison.OrdinalIgnoreCase))
        {
            return DriverLicenseExpiryState.Unlimited;
        }

        if (!expiryDate.HasValue || string.Equals(expiryStatus, "Unknown", StringComparison.OrdinalIgnoreCase))
        {
            return DriverLicenseExpiryState.Unknown;
        }

        var reference = today ?? TodayVietnam();
        if (expiryDate.Value < reference)
        {
            return DriverLicenseExpiryState.Expired;
        }

        if (expiryDate.Value <= reference.AddDays(ExpiringSoonDays))
        {
            return DriverLicenseExpiryState.ExpiringSoon;
        }

        return DriverLicenseExpiryState.Valid;
    }

    public static bool IsExpired(
        DateOnly? expiryDate,
        string? expiryStatus,
        DateOnly? today = null)
        => Evaluate(expiryDate, expiryStatus, today) == DriverLicenseExpiryState.Expired;

    /// <summary>Số ngày còn lại (âm nếu đã hết hạn); null khi không có ngày.</summary>
    public static int? DaysRemaining(DateOnly? expiryDate, DateOnly? today = null)
        => expiryDate.HasValue
            ? expiryDate.Value.DayNumber - (today ?? TodayVietnam()).DayNumber
            : null;

    public static string FormatDate(DateOnly? value)
        => value?.ToString("dd/MM/yyyy") ?? string.Empty;
}
