namespace MoveVN.Domain.Entities;

public static class CmsAssetKind
{
    public const string Banner = "BANNER";
    public const string Content = "CONTENT";
}

public static class CmsAssetStatus
{
    public const string Active = "ACTIVE";
    public const string Orphaned = "ORPHANED";
}

/// <summary>
/// Ownership registry for Cloudinary assets managed by CMS V2.
/// HTML content remains responsible for rendering; this table answers
/// "which Cloudinary publicIds belong to this CmsPage" for safe cleanup.
/// Legacy URL-only references (no row here) are grandfathered and never deleted.
/// </summary>
public class CmsAsset
{
    public int Id { get; set; }
    public int CmsPageId { get; set; }
    public string PublicId { get; set; } = string.Empty;
    public string Url { get; set; } = string.Empty;
    public string Kind { get; set; } = CmsAssetKind.Content;
    public string Status { get; set; } = CmsAssetStatus.Active;
    public DateTime CreatedAt { get; set; } = DateTime.UtcNow;
    public DateTime UpdatedAt { get; set; } = DateTime.UtcNow;

    public CmsPage? CmsPage { get; set; }
}
