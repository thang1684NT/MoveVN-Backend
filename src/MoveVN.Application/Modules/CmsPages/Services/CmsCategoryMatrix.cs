using MoveVN.Domain.Entities;

namespace MoveVN.Application.Modules.CmsPages.Services;

/// <summary>
/// Official ContentType x Category matrix (BA-confirmed, Option A; HELP retired).
/// Category is a level-2 classification whose meaning depends on ContentType.
/// Only the 7 pairs below are valid for new writes/edits.
/// </summary>
public static class CmsCategoryMatrix
{
    public static readonly IReadOnlyDictionary<string, IReadOnlyList<string>> AllowedByContentType =
        new Dictionary<string, IReadOnlyList<string>>(StringComparer.Ordinal)
        {
            [CmsPageContentType.Policy] = [CmsPageCategory.Regulation, CmsPageCategory.General],
            [CmsPageContentType.Guide] = [CmsPageCategory.General, CmsPageCategory.Owner, CmsPageCategory.Customer],
            [CmsPageContentType.Faq] = [CmsPageCategory.General, CmsPageCategory.Owner, CmsPageCategory.Customer],
        };

    public static IReadOnlyList<string> AllowedFor(string contentType)
        => AllowedByContentType.TryGetValue(contentType, out var allowed) ? allowed : [];

    /// <summary>
    /// Null/empty category stays allowed for legacy compatibility (uncategorized pages
    /// predate the matrix). Any explicit category must form a valid pair — and the
    /// retired POLICY and HELP categories are never valid for new writes.
    /// </summary>
    public static bool IsValidCombination(string? contentType, string? category)
    {
        if (string.IsNullOrWhiteSpace(category))
            return true;
        var cat = category.Trim().ToUpperInvariant();
        if (cat == CmsPageCategory.Policy || cat == CmsPageCategory.Help)
            return false;
        if (string.IsNullOrWhiteSpace(contentType))
            return false;
        var type = contentType.Trim().ToUpperInvariant();
        return AllowedByContentType.TryGetValue(type, out var allowed)
            && allowed.Contains(cat, StringComparer.Ordinal);
    }

    public static string DescribeAllowed(string contentType)
        => AllowedFor(contentType) is { Count: > 0 } allowed
            ? string.Join(", ", allowed)
            : "(không có)";
}
