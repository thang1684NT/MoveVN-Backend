namespace MoveVN.Application.Modules.CmsPages.DTOs;

public class CmsPolicyMetadata
{
    public string? PolicyKey { get; set; }
    public string? PolicyScope { get; set; }
    public DateTime? EffectiveFromUtc { get; set; }
    public DateTime? EffectiveToUtc { get; set; }
    public int? SupersedesPageId { get; set; }
    public bool UpdatePolicyMetadata { get; set; }
}

public class CmsPageNavigationItem
{
    public string Slug { get; set; } = string.Empty;
    public string Title { get; set; } = string.Empty;
    public string? ContentType { get; set; }
    public string? Category { get; set; }
    public string? Description { get; set; }
}

public class CmsPageResponse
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
    public string Status { get; set; } = string.Empty;
    public DateTime? PublishedAt { get; set; }
    public int Version { get; set; }
    public string? PolicyKey { get; set; }
    public string PolicyScope { get; set; } = "public";
    public DateTime? EffectiveFromUtc { get; set; }
    public DateTime? EffectiveToUtc { get; set; }
    public int? SupersedesPageId { get; set; }
    public string ContentHash { get; set; } = "";
    public bool IsActive { get; set; }
    public long UpdatedBy { get; set; }
    public DateTime CreatedAt { get; set; }
    public DateTime UpdatedAt { get; set; }
    /// <summary>Locale thực tế đã resolve cho Title/Description/Content ("en"|"vi"). Null khi không áp dụng.</summary>
    public string? ResolvedLocale { get; set; }
    /// <summary>Chỉ set ở admin list: trạng thái bản EN ("missing"|"stale"|"ok"). Null khi không áp dụng.</summary>
    public string? EnState { get; set; }
}

public class CreateCmsPageRequest : CmsPolicyMetadata
{
    public string Slug { get; set; } = string.Empty;
    public string Title { get; set; } = string.Empty;
    public string Content { get; set; } = string.Empty;
    public string? ContentType { get; set; }
    public string? Category { get; set; }
    public string? Description { get; set; }
    public string? BannerImageUrl { get; set; }
    public string? BannerImagePublicId { get; set; }
    public int? DisplayOrder { get; set; }
    public string? Status { get; set; }
}

public class UpdateCmsPageRequest : CmsPolicyMetadata
{
    public string Title { get; set; } = string.Empty;
    public string Content { get; set; } = string.Empty;
    public bool IsActive { get; set; }
    public string? ContentType { get; set; }
    public string? Category { get; set; }
    public string? Description { get; set; }
    public string? BannerImageUrl { get; set; }
    public string? BannerImagePublicId { get; set; }
    public int? DisplayOrder { get; set; }
    public string? Status { get; set; }
    public int? ExpectedVersion { get; set; }
}

public static class CmsBannerSaveMode
{
    public const string Keep = "keep";
    public const string Remove = "remove";
    public const string Upload = "upload";
}

/// <summary>
/// A not-yet-uploaded image sent together with the CMS Save request.
/// The stream is owned by the caller; the service disposes it after upload.
/// </summary>
public class CmsPendingImageFile
{
    public string ClientId { get; set; } = string.Empty;
    public string FileName { get; set; } = string.Empty;
    public string? ContentType { get; set; }
    public long Length { get; set; }
    public Stream Content { get; set; } = Stream.Null;
}

/// <summary>
/// Single multipart CMS save (create when Id is null, update otherwise).
/// Content carries local-only markers (cms-pending-image://clientId) for pending files.
/// </summary>
public class SaveCmsPageRequest : CmsPolicyMetadata
{
    public int? Id { get; set; }
    public string? Slug { get; set; }
    public string Title { get; set; } = string.Empty;
    public string Content { get; set; } = string.Empty;
    public string? ContentType { get; set; }
    public string? Category { get; set; }
    public string? Description { get; set; }
    public int? DisplayOrder { get; set; }
    public string? Status { get; set; }
    public bool IsActive { get; set; } = true;
    public int? ExpectedVersion { get; set; }
    public string BannerMode { get; set; } = CmsBannerSaveMode.Keep;
    public CmsPendingImageFile? BannerFile { get; set; }
    public List<CmsPendingImageFile> ContentFiles { get; set; } = [];
}

public record CmsUploadedFileInfo(string ClientId, string Url, string PublicId, string Kind);

public record CmsFailedFileInfo(string ClientId, string FileName, string Error);

public class SaveCmsPageResult
{
    public CmsPageResponse Page { get; set; } = new();
    public List<CmsUploadedFileInfo> UploadedFiles { get; set; } = [];
    public List<CmsFailedFileInfo> FailedFiles { get; set; } = [];
    public List<string> RemovedPublicIds { get; set; } = [];
    public List<string> Warnings { get; set; } = [];
}

public class CmsPageTranslationResponse
{
    public string Locale { get; set; } = "en";
    public string Title { get; set; } = string.Empty;
    public string? Description { get; set; }
    public string Content { get; set; } = string.Empty;
    public int Version { get; set; }
    public long UpdatedBy { get; set; }
    public DateTime UpdatedAt { get; set; }
    /// <summary>"ok" | "stale" (vi s?a sau l?n luu en). "missing" ch? xu?t hi?n qua EnState ? list admin.</summary>
    public string State { get; set; } = "ok";
}

public class SaveCmsPageTranslationRequest
{
    public string Title { get; set; } = string.Empty;
    public string? Description { get; set; }
    public string Content { get; set; } = string.Empty;
    /// <summary>Optimistic concurrency: version d� n?p ? form. Thi?u = b? qua ki?m tra (r?i ro ghi d�).</summary>
    public int? ExpectedVersion { get; set; }
}
