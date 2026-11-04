namespace MoveVN.Application.Common.Languages;

/// <summary>
/// Normalize raw Accept-Language / query values to "en" | "vi" (or null = chưa quyết định/không hỗ trợ).
/// Chấp nhận các giá trị như "en", "en-US", "en-US,en;q=0.9", "vi", "vi-VN".
/// </summary>
public static class LanguageResolver
{
    public static string? Normalize(string? raw)
    {
        if (string.IsNullOrWhiteSpace(raw))
            return null;

        var first = raw.Split(',', StringSplitOptions.RemoveEmptyEntries)
            .Select(part => part.Split(';')[0].Trim())
            .FirstOrDefault(part => !string.IsNullOrWhiteSpace(part));
        if (first is null)
            return null;

        var lower = first.ToLowerInvariant();
        if (lower.StartsWith("en", StringComparison.Ordinal))
            return "en";
        if (lower.StartsWith("vi", StringComparison.Ordinal))
            return "vi";
        return null;
    }

    /// <summary>Locale được phép lưu bản dịch qua API admin.</summary>
    public static bool IsSupportedTranslationLocale(string? locale)
        => Normalize(locale) is "en";
}
