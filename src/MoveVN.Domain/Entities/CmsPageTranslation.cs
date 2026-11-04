namespace MoveVN.Domain.Entities;

/// <summary>
/// Bản dịch nội dung CMS theo locale (vd: "en"). Bảng gốc CmsPages giữ bản tiếng Việt
/// làm source of truth (status/banner/version/category), bảng này chỉ giữ Title/Description/Content
/// đã dịch. Xóa trang gốc → bản dịch cascade theo.
/// </summary>
public class CmsPageTranslation
{
    public int Id { get; set; }

    public int PageId { get; set; }

    public string Locale { get; set; } = string.Empty;

    public string Title { get; set; } = string.Empty;

    public string? Description { get; set; }

    public string Content { get; set; } = string.Empty;

    /// <summary>Optimistic concurrency riêng cho bản dịch (không đụng CmsPages.Version).</summary>
    public int Version { get; set; } = 1;

    public long UpdatedBy { get; set; }

    public DateTime CreatedAt { get; set; } = DateTime.UtcNow;

    public DateTime UpdatedAt { get; set; } = DateTime.UtcNow;

    public CmsPage Page { get; set; } = null!;
}
