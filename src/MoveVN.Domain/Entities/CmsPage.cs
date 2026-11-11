namespace MoveVN.Domain.Entities;

public static class CmsPageContentType
{
    public const string Policy = "POLICY";
    public const string Guide = "GUIDE";
    public const string Faq = "FAQ";
}

public static class CmsPageCategory
{
    public const string Policy = "POLICY";
    public const string Regulation = "REGULATION";
    public const string Help = "HELP";
    public const string General = "GENERAL";
    public const string Owner = "OWNER";
    public const string Customer = "CUSTOMER";
}

public static class CmsPageStatus
{
    public const string Draft = "DRAFT";
    public const string Published = "PUBLISHED";
}

public class CmsPage
{
    public int Id { get; set; }
    public string Slug { get; set; } = string.Empty;
    public string Title { get; set; } = string.Empty;
    public string Content { get; set; } = string.Empty;
    public string? ContentType { get; set; }
    public string? Category { get; set; }
    public string? Description { get; set; }
    public string? BannerImageUrl { get; set; }
    public string? BannerImagePublicId { get; set; }
    public int DisplayOrder { get; set; }
    public string Status { get; set; } = CmsPageStatus.Published;
    public DateTime? PublishedAt { get; set; }
    public int Version { get; set; } = 1;
    public string? PolicyKey { get; set; }
    public string PolicyScope { get; set; } = "public";
    public DateTime? EffectiveFromUtc { get; set; }
    public DateTime? EffectiveToUtc { get; set; }
    public int? SupersedesPageId { get; set; }
    public string ContentHash { get; set; } = "";
    public bool IsActive { get; set; } = true;
    public long UpdatedBy { get; set; }
    public DateTime CreatedAt { get; set; } = DateTime.UtcNow;
    public DateTime UpdatedAt { get; set; } = DateTime.UtcNow;

    public ICollection<CmsAsset> Assets { get; set; } = new List<CmsAsset>();
}

// Append-only citation snapshots; deliberately retained when the mutable CMS page is removed.
public sealed class CmsPolicyRevision
{
    public int PageId { get; set; }
    public int Version { get; set; }
    public string SnapshotJson { get; set; } = "";
    public string ContentHash { get; set; } = "";
    public DateTime RecordedAt { get; set; } = DateTime.UtcNow;
}
