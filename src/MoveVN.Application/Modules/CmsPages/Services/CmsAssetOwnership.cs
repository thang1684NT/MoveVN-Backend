using System.Text.RegularExpressions;

namespace MoveVN.Application.Modules.CmsPages.Services;

/// <summary>
/// Central rules for CMS V2 Cloudinary asset ownership.
/// HARD SAFETY RULE: only publicIds under "movevn/cms/" may ever be deleted by CMS flows.
/// Anything else (banners, vehicles, private identity docs, avatars, ...) must be left alone.
/// </summary>
public static class CmsAssetOwnership
{
    public const string NamespacePrefix = "movevn/cms/";
    public const string StagingSegment = "staging";

    public const int MaxFilesPerSave = 100;
    public const int SoftWarnFileThreshold = 50;
    public const long MaxBytesPerFile = 5 * 1024 * 1024;

    public const int UploadConcurrency = 4;

    public static readonly string[] AllowedExtensions = [".jpg", ".jpeg", ".png", ".webp"];

    /// <summary>Local-only marker placed in editor HTML for not-yet-uploaded images. Never persisted.</summary>
    public const string PendingMarkerScheme = "cms-pending-image://";

    private static readonly Regex PendingMarkerRegex =
        new(Regex.Escape(PendingMarkerScheme) + @"([A-Za-z0-9_-]+)", RegexOptions.Compiled);

    private static readonly Regex CloudinarySrcRegex =
        new(@"https?://res\.cloudinary\.com/[^\s""'<> ()]+", RegexOptions.Compiled | RegexOptions.IgnoreCase);

    private static readonly Regex CloudinaryPublicIdRegex =
        new(@"/image/upload/(?:v\d+/)?(.+)$", RegexOptions.Compiled | RegexOptions.IgnoreCase);

    public static bool IsCmsOwned(string? publicId)
        => !string.IsNullOrWhiteSpace(publicId)
            && publicId.StartsWith(NamespacePrefix, StringComparison.Ordinal);

    public static string StagingNamespace(string operationId)
        => $"{NamespacePrefix}{StagingSegment}/{operationId}";

    public static string PageNamespace(int pageId)
        => $"{NamespacePrefix}{pageId}";

    public static string BuildPublicId(string @namespace, string kindSegment)
        => $"{@namespace}/{kindSegment}/{Guid.NewGuid():N}";

    public static string MarkerFor(string clientId)
        => $"{PendingMarkerScheme}{clientId}";

    public static IReadOnlyList<string> FindPendingClientIds(string? html)
    {
        if (string.IsNullOrEmpty(html))
            return [];
        return PendingMarkerRegex.Matches(html).Select(m => m.Groups[1].Value).Distinct().ToList();
    }

    /// <summary>
    /// Replaces pending markers with uploaded URLs. Markers without a successful upload
    /// are removed so failed files are never persisted as references. Any leftover
    /// marker (unknown clientId) is stripped and reported via <paramref name="strippedCount"/>.
    /// </summary>
    public static string ResolveMarkers(string html, IReadOnlyDictionary<string, string> markerToUrl, out int strippedCount)
    {
        var removed = 0;
        var resolved = PendingMarkerRegex.Replace(html, match =>
        {
            var clientId = match.Groups[1].Value;
            if (markerToUrl.TryGetValue(clientId, out var url))
                return url;
            removed++;
            return string.Empty;
        });
        strippedCount = removed;
        return resolved;
    }

    /// <summary>
    /// Best-effort extraction of CMS-owned publicIds referenced by stored HTML.
    /// Used only for reconciliation against the CmsAsset registry (which stays primary).
    /// Grandfathered URL-only images without a registry row are never touched.
    /// </summary>
    public static HashSet<string> ExtractReferencedPublicIds(string? html)
    {
        var refs = new HashSet<string>(StringComparer.Ordinal);
        if (string.IsNullOrEmpty(html))
            return refs;

        foreach (Match src in CloudinarySrcRegex.Matches(html))
        {
            var publicId = PublicIdFromUrl(src.Value);
            if (IsCmsOwned(publicId))
                refs.Add(publicId);
        }
        return refs;
    }

    public static HashSet<string> ExtractReferencedUrls(string? html)
    {
        var urls = new HashSet<string>(StringComparer.Ordinal);
        if (string.IsNullOrEmpty(html))
            return urls;

        foreach (Match src in CloudinarySrcRegex.Matches(html))
            urls.Add(src.Value);
        return urls;
    }

    private static string? PublicIdFromUrl(string url)
    {
        var clean = url.Split('?')[0];
        var match = CloudinaryPublicIdRegex.Match(clean);
        if (!match.Success)
            return null;
        var publicId = match.Groups[1].Value;
        // Stored publicIds have no extension; delivery URLs may append one.
        var dot = publicId.LastIndexOf('.');
        var slash = publicId.LastIndexOf('/');
        if (dot > slash && clean.Length - dot <= 6)
            publicId = publicId[..dot];
        return string.IsNullOrWhiteSpace(publicId) ? null : publicId;
    }

    public static bool HasAllowedExtension(string fileName)
    {
        var dot = fileName.LastIndexOf('.');
        if (dot < 0)
            return false;
        var ext = fileName[dot..].ToLowerInvariant();
        return AllowedExtensions.Contains(ext, StringComparer.Ordinal);
    }
}
