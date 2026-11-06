using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Logging;
using MoveVN.Application.Common.Errors;
using MoveVN.Application.Common.Exceptions;
using MoveVN.Application.Common.Interfaces;
using MoveVN.Application.Common.Models;
using MoveVN.Application.Interfaces;
using MoveVN.Application.Modules.CmsPages.DTOs;
using MoveVN.Application.Modules.CmsPages.Interfaces;
using MoveVN.Domain.Entities;

namespace MoveVN.Application.Modules.CmsPages.Services;

public class CmsPageService : ICmsPageService
{
    private readonly IVehicleCatalogRepository _repository;
    private readonly ICloudinaryService _cloudinary;
    private readonly ILogger<CmsPageService> _logger;

    public CmsPageService(
        IVehicleCatalogRepository repository,
        ICloudinaryService cloudinary,
        ILogger<CmsPageService> logger)
    {
        _repository = repository;
        _cloudinary = cloudinary;
        _logger = logger;
    }

    public async Task<List<CmsPageNavigationItem>> GetNavigationAsync(string? contentType = null, string? category = null, CancellationToken cancellationToken = default)
    {
        var query = _repository.CmsPages
            .Where(x => x.IsActive && x.Status == CmsPageStatus.Published);

        var normalizedType = NormalizeContentType(contentType);
        if (!string.IsNullOrEmpty(normalizedType))
            query = query.Where(x => x.ContentType == normalizedType);

        var normalizedCategory = NormalizeCategory(category);
        if (!string.IsNullOrEmpty(normalizedCategory))
        {
            // BA rule: FAQ + GENERAL appears in both Owner and Customer tabs.
            if (normalizedType == CmsPageContentType.Faq
                && (normalizedCategory == CmsPageCategory.Owner || normalizedCategory == CmsPageCategory.Customer))
            {
                query = query.Where(x => x.Category == normalizedCategory || x.Category == CmsPageCategory.General);
            }
            else
            {
                query = query.Where(x => x.Category == normalizedCategory);
            }
        }

        return await query
            .OrderBy(x => x.DisplayOrder)
            .ThenBy(x => x.Id)
            .Select(x => new CmsPageNavigationItem { Slug = x.Slug, Title = x.Title, ContentType = x.ContentType, Category = x.Category, Description = x.Description })
            .ToListAsync(cancellationToken);
    }

    public async Task<PagedResult<CmsPageResponse>> GetAllAsync(string? keyword, int page, int pageSize, string? status = null, string? contentType = null, string? category = null, CancellationToken cancellationToken = default)
    {
        var query = _repository.CmsPages.AsQueryable();

        if (!string.IsNullOrWhiteSpace(keyword))
        {
            var kw = keyword.Trim().ToLower();
            query = query.Where(x => x.Title.ToLower().Contains(kw) || x.Slug.ToLower().Contains(kw));
        }

        var normalizedStatus = NormalizeStatus(status);
        if (!string.IsNullOrEmpty(normalizedStatus))
            query = query.Where(x => x.Status == normalizedStatus);

        var normalizedType = NormalizeContentType(contentType);
        if (!string.IsNullOrEmpty(normalizedType))
            query = query.Where(x => x.ContentType == normalizedType);

        var normalizedCategory = NormalizeCategory(category);
        if (!string.IsNullOrEmpty(normalizedCategory))
            query = query.Where(x => x.Category == normalizedCategory);

        query = query.OrderByDescending(x => x.UpdatedAt).ThenByDescending(x => x.Id);
        var totalCount = await query.CountAsync(cancellationToken);
        var items = await Project(query).Skip((page - 1) * pageSize).Take(pageSize).ToListAsync(cancellationToken);

        return new PagedResult<CmsPageResponse> { Items = items, TotalCount = totalCount, Page = page, PageSize = pageSize };
    }

    public async Task<CmsPageResponse> GetByIdAsync(int id, CancellationToken cancellationToken = default)
    {
        var response = await Project(_repository.CmsPages.Where(x => x.Id == id)).FirstOrDefaultAsync(cancellationToken);
        return response ?? throw new AppException(ErrorCode.CMS_PAGE_NOT_FOUND);
    }

    public async Task<CmsPageResponse?> GetBySlugAsync(string slug, CancellationToken cancellationToken = default)
    {
        var normalizedSlug = slug.Trim().ToLower();
        return await Project(_repository.CmsPages.Where(x => x.Slug == normalizedSlug && x.IsActive && x.Status == CmsPageStatus.Published)).FirstOrDefaultAsync(cancellationToken);
    }

    public async Task<CmsPageResponse> CreateAsync(CreateCmsPageRequest request, long userId, CancellationToken cancellationToken = default)
    {
        var slug = request.Slug.Trim().ToLower();
        var exists = await _repository.CmsPages.AnyAsync(x => x.Slug == slug, cancellationToken);
        if (exists)
            throw new AppException(ErrorCode.CMS_PAGE_DUPLICATED);

        var status = NormalizeStatus(request.Status) ?? CmsPageStatus.Published;
        var contentType = NormalizeContentType(request.ContentType);
        var category = NormalizeCategory(request.Category);
        GuardValidCombination(contentType, category);
        var entity = new CmsPage
        {
            Slug = slug,
            Title = request.Title.Trim(),
            Content = request.Content.Trim(),
            ContentType = contentType,
            Category = category,
            Description = request.Description?.Trim(),
            BannerImageUrl = request.BannerImageUrl?.Trim(),
            BannerImagePublicId = request.BannerImagePublicId?.Trim(),
            DisplayOrder = request.DisplayOrder ?? 0,
            Status = status,
            PublishedAt = status == CmsPageStatus.Published ? DateTime.UtcNow : null,
            Version = 1,
            IsActive = status == CmsPageStatus.Published,
            UpdatedBy = userId,
            CreatedAt = DateTime.UtcNow,
            UpdatedAt = DateTime.UtcNow
        };

        ApplyPolicyMetadata(entity, request, true);
        _repository.Add(entity);
        try
        {
            await _repository.SaveChangesAsync(cancellationToken);
        }
        catch (DbUpdateException ex) when (IsSlugConflict(ex))
        {
            throw new AppException(ErrorCode.CMS_PAGE_DUPLICATED);
        }
        return await GetByIdAsync(entity.Id, cancellationToken);
    }

    public async Task<CmsPageResponse> UpdateAsync(int id, UpdateCmsPageRequest request, long userId, CancellationToken cancellationToken = default)
    {
        var entity = await _repository.CmsPages.FirstOrDefaultAsync(x => x.Id == id, cancellationToken)
            ?? throw new AppException(ErrorCode.CMS_PAGE_NOT_FOUND);

        if (request.ExpectedVersion.HasValue && request.ExpectedVersion.Value != entity.Version)
            throw new AppException(ErrorCode.CMS_PAGE_VERSION_CONFLICT);

        if (request.ContentType is not null || request.Category is not null)
        {
            var effectiveType = request.ContentType is not null ? NormalizeContentType(request.ContentType) : entity.ContentType;
            var effectiveCategory = request.Category is not null ? NormalizeCategory(request.Category) : entity.Category;
            GuardValidCombination(effectiveType, effectiveCategory);
        }

        entity.Title = request.Title.Trim();
        ApplyPolicyMetadata(entity, request, false);
        entity.Content = request.Content.Trim();
        if (request.ContentType is not null)
            entity.ContentType = NormalizeContentType(request.ContentType);
        if (request.Category is not null)
            entity.Category = NormalizeCategory(request.Category);
        if (request.Description is not null)
            entity.Description = request.Description.Trim();
        if (request.BannerImageUrl is not null)
            entity.BannerImageUrl = request.BannerImageUrl.Trim();
        if (request.BannerImagePublicId is not null)
            entity.BannerImagePublicId = request.BannerImagePublicId.Trim();
        if (request.DisplayOrder.HasValue)
            entity.DisplayOrder = request.DisplayOrder.Value;

        ApplyStatusTransition(entity, NormalizeStatus(request.Status), request.IsActive);

        entity.Version = entity.Version + 1;
        entity.UpdatedBy = userId;
        entity.UpdatedAt = DateTime.UtcNow;

        await _repository.SaveChangesAsync(cancellationToken);
        return await GetByIdAsync(id, cancellationToken);
    }

    public async Task DeleteAsync(int id, CancellationToken cancellationToken = default)
    {
        var entity = await _repository.CmsPages.FirstOrDefaultAsync(x => x.Id == id, cancellationToken)
            ?? throw new AppException(ErrorCode.CMS_PAGE_NOT_FOUND);

        var ownedPublicIds = await _repository.CmsAssets
            .Where(x => x.CmsPageId == id)
            .Select(x => x.PublicId)
            .ToListAsync(cancellationToken);

        // Delete DB first (FK cascade removes asset rows): a Cloudinary failure
        // must never resurrect or block the CMS deletion.
        _repository.Remove(entity);
        await _repository.SaveChangesAsync(cancellationToken);

        // Best-effort Cloudinary cleanup, strictly per-asset with ownership validation.
        foreach (var publicId in ownedPublicIds)
            await TryDeleteCmsAssetAsync(id, publicId, operationId: null, cancellationToken);
    }

    public async Task<SaveCmsPageResult> SaveWithImagesAsync(SaveCmsPageRequest request, long userId, CancellationToken cancellationToken = default)
    {
        var isCreate = !request.Id.HasValue;
        GuardSaveMetadata(request, isCreate);

        var bannerMode = (request.BannerMode ?? CmsBannerSaveMode.Keep).Trim().ToLowerInvariant();
        if (bannerMode != CmsBannerSaveMode.Keep && bannerMode != CmsBannerSaveMode.Remove && bannerMode != CmsBannerSaveMode.Upload)
            throw new AppException(ErrorCode.CMS_IMAGE_INVALID, ["Chế độ banner không hợp lệ."]);
        if (bannerMode == CmsBannerSaveMode.Upload && request.BannerFile is null)
            throw new AppException(ErrorCode.CMS_IMAGE_INVALID, ["Chế độ upload banner nhưng thiếu file ảnh."]);

        var contentFiles = request.ContentFiles ?? [];
        var totalFiles = contentFiles.Count + (request.BannerFile is not null ? 1 : 0);
        if (totalFiles > CmsAssetOwnership.MaxFilesPerSave)
            throw new AppException(ErrorCode.CMS_TOO_MANY_IMAGES, [$"Tối đa {CmsAssetOwnership.MaxFilesPerSave} ảnh cho một lần lưu."]);

        var seenClientIds = new HashSet<string>(StringComparer.Ordinal);
        foreach (var file in contentFiles)
        {
            GuardPendingFile(file, requireClientId: true);
            if (!seenClientIds.Add(file.ClientId))
                throw new AppException(ErrorCode.CMS_IMAGE_INVALID, [$"Mã ảnh trùng lặp: {file.ClientId}."]);
        }
        if (request.BannerFile is not null)
            GuardPendingFile(request.BannerFile, requireClientId: false);

        var result = new SaveCmsPageResult();
        if (totalFiles >= CmsAssetOwnership.SoftWarnFileThreshold)
            result.Warnings.Add($"Trang có {totalFiles} ảnh trong lần lưu này (ngưỡng cảnh báo {CmsAssetOwnership.SoftWarnFileThreshold}).");

        CmsPage? entity = null;
        List<CmsAsset> existingAssets = [];
        if (!isCreate)
        {
            entity = await _repository.CmsPages.FirstOrDefaultAsync(x => x.Id == request.Id!.Value, cancellationToken)
                ?? throw new AppException(ErrorCode.CMS_PAGE_NOT_FOUND);
            if (request.ExpectedVersion.HasValue && request.ExpectedVersion.Value != entity.Version)
                throw new AppException(ErrorCode.CMS_PAGE_VERSION_CONFLICT);
            existingAssets = await _repository.CmsAssets.Where(x => x.CmsPageId == entity.Id).ToListAsync(cancellationToken);
        }

        var operationId = Guid.NewGuid().ToString("N");
        // Create flow has no pageId yet: upload into staging. Update flow uploads
        // straight into the final page namespace. Both are CMS-owned for cleanup.
        var uploadNamespace = isCreate
            ? CmsAssetOwnership.StagingNamespace(operationId)
            : CmsAssetOwnership.PageNamespace(request.Id!.Value);

        // Files whose marker no longer exists in the HTML (removed before Save) are
        // skipped entirely: 0 upload, 0 orphan.
        var referencedClientIds = CmsAssetOwnership.FindPendingClientIds(request.Content).ToHashSet(StringComparer.Ordinal);
        var skippedUnreferenced = contentFiles.Where(f => !referencedClientIds.Contains(f.ClientId)).ToList();
        foreach (var skipped in skippedUnreferenced)
        {
            result.Warnings.Add($"Ảnh \"{skipped.FileName}\" không còn trong nội dung nên không được tải lên.");
            _logger.LogInformation("CMS save {OperationId}: skipping unreferenced pending image {ClientId}.", operationId, skipped.ClientId);
        }
        var filesToUpload = contentFiles.Where(f => referencedClientIds.Contains(f.ClientId)).ToList();

        var uploaded = await UploadPendingFilesAsync(uploadNamespace, filesToUpload, request.BannerFile, operationId, cancellationToken);
        result.UploadedFiles.AddRange(uploaded.Uploaded);
        result.FailedFiles.AddRange(uploaded.Failed);

        var markerToUrl = uploaded.Uploaded.ToDictionary(x => x.ClientId, x => x.Url, StringComparer.Ordinal);
        var finalContent = CmsAssetOwnership.ResolveMarkers(request.Content, markerToUrl, out var strippedCount);
        if (strippedCount > 0)
            result.Warnings.Add($"{strippedCount} ảnh tải lên thất bại đã được gỡ khỏi nội dung. Vui lòng thử lại.");
        foreach (var failed in uploaded.Failed)
            result.Warnings.Add($"Tải ảnh \"{failed.FileName}\" thất bại: {failed.Error}.");

        string? newBannerUrl = null;
        string? newBannerPublicId = null;
        var newBanner = uploaded.Uploaded.FirstOrDefault(x => x.Kind == CmsAssetKind.Banner);
        if (newBanner is not null)
        {
            newBannerUrl = newBanner.Url;
            newBannerPublicId = newBanner.PublicId;
        }

        var stagedPublicIds = uploaded.Uploaded.Select(x => x.PublicId).ToList();
        try
        {
            CmsPageResponse page;
            if (isCreate)
                page = await InsertPageWithAssetsAsync(request, finalContent, newBannerUrl, newBannerPublicId, uploaded.Uploaded, userId, operationId, cancellationToken);
            else
                page = await UpdatePageWithAssetsAsync(entity!, existingAssets, request, finalContent, bannerMode, newBannerUrl, newBannerPublicId, uploaded.Uploaded, userId, operationId, result, cancellationToken);

            result.Page = page;
        }
        catch
        {
            // DB failed after Cloudinary uploads: compensate so staged assets don't linger silently.
            await CompensateUploadsAsync(null, stagedPublicIds, operationId, cancellationToken);
            throw;
        }

        return result;
    }

    private async Task<CmsPageResponse> InsertPageWithAssetsAsync(
        SaveCmsPageRequest request,
        string finalContent,
        string? bannerUrl,
        string? bannerPublicId,
        List<CmsUploadedFileInfo> uploaded,
        long userId,
        string operationId,
        CancellationToken cancellationToken)
    {
        var slug = request.Slug!.Trim().ToLower();
        var exists = await _repository.CmsPages.AnyAsync(x => x.Slug == slug, cancellationToken);
        if (exists)
            throw new AppException(ErrorCode.CMS_PAGE_DUPLICATED);

        var status = NormalizeStatus(request.Status) ?? CmsPageStatus.Published;
        var contentType = NormalizeContentType(request.ContentType);
        var category = NormalizeCategory(request.Category);
        GuardValidCombination(contentType, category);
        var entity = new CmsPage
        {
            Slug = slug,
            Title = request.Title.Trim(),
            Content = finalContent.Trim(),
            ContentType = contentType,
            Category = category,
            Description = request.Description?.Trim(),
            BannerImageUrl = bannerUrl,
            BannerImagePublicId = bannerPublicId,
            DisplayOrder = request.DisplayOrder ?? 0,
            Status = status,
            PublishedAt = status == CmsPageStatus.Published ? DateTime.UtcNow : null,
            Version = 1,
            IsActive = status == CmsPageStatus.Published,
            UpdatedBy = userId,
            CreatedAt = DateTime.UtcNow,
            UpdatedAt = DateTime.UtcNow
        };

        ApplyPolicyMetadata(entity, request, true);
        _repository.Add(entity);
        await _repository.SaveChangesAsync(cancellationToken);

        foreach (var file in uploaded)
        {
            _repository.Add(new CmsAsset
            {
                CmsPageId = entity.Id,
                PublicId = file.PublicId,
                Url = file.Url,
                Kind = file.Kind,
                Status = CmsAssetStatus.Active,
                CreatedAt = DateTime.UtcNow,
                UpdatedAt = DateTime.UtcNow
            });
        }
        await _repository.SaveChangesAsync(cancellationToken);

        _logger.LogInformation(
            "CMS page {PageId} created with {AssetCount} assets. Operation {OperationId}.",
            entity.Id, uploaded.Count, operationId);
        return await GetByIdAsync(entity.Id, cancellationToken);
    }

    private async Task<CmsPageResponse> UpdatePageWithAssetsAsync(
        CmsPage entity,
        List<CmsAsset> existingAssets,
        SaveCmsPageRequest request,
        string finalContent,
        string bannerMode,
        string? newBannerUrl,
        string? newBannerPublicId,
        List<CmsUploadedFileInfo> uploaded,
        long userId,
        string operationId,
        SaveCmsPageResult result,
        CancellationToken cancellationToken)
    {
        var effectiveType = request.ContentType is not null ? NormalizeContentType(request.ContentType) : entity.ContentType;
        var effectiveCategory = request.Category is not null ? NormalizeCategory(request.Category) : entity.Category;
        GuardValidCombination(effectiveType, effectiveCategory);

        entity.Title = request.Title.Trim();
        entity.Content = finalContent.Trim();
        ApplyPolicyMetadata(entity, request, false);
        if (request.ContentType is not null)
            entity.ContentType = NormalizeContentType(request.ContentType);
        if (request.Category is not null)
            entity.Category = NormalizeCategory(request.Category);
        if (request.Description is not null)
            entity.Description = request.Description.Trim();
        if (request.DisplayOrder.HasValue)
            entity.DisplayOrder = request.DisplayOrder.Value;

        ApplyStatusTransition(entity, NormalizeStatus(request.Status), request.IsActive);

        // Banner handling: keep = untouched; remove/upload mutate legacy fields.
        string? replacedBannerPublicId = null;
        if (bannerMode == CmsBannerSaveMode.Remove)
        {
            replacedBannerPublicId = entity.BannerImagePublicId;
            entity.BannerImageUrl = null;
            entity.BannerImagePublicId = null;
        }
        else if (bannerMode == CmsBannerSaveMode.Upload && newBannerUrl is not null)
        {
            replacedBannerPublicId = entity.BannerImagePublicId;
            entity.BannerImageUrl = newBannerUrl;
            entity.BannerImagePublicId = newBannerPublicId;
        }

        foreach (var file in uploaded)
        {
            _repository.Add(new CmsAsset
            {
                CmsPageId = entity.Id,
                PublicId = file.PublicId,
                Url = file.Url,
                Kind = file.Kind,
                Status = CmsAssetStatus.Active,
                CreatedAt = DateTime.UtcNow,
                UpdatedAt = DateTime.UtcNow
            });
        }

        // Reconcile obsolete assets: registry is primary, new HTML is the new truth.
        // CONTENT assets: unreferenced by new HTML => obsolete.
        var referencedPublicIds = CmsAssetOwnership.ExtractReferencedPublicIds(finalContent);
        var referencedUrls = CmsAssetOwnership.ExtractReferencedUrls(finalContent);
        var obsolete = existingAssets
            .Where(a => a.Status == CmsAssetStatus.Active
                && a.Kind == CmsAssetKind.Content
                && !referencedPublicIds.Contains(a.PublicId)
                && !referencedUrls.Contains(a.Url))
            .ToList();

        // Banner asset replaced/removed => obsolete (matched via legacy field value).
        if (replacedBannerPublicId is not null)
        {
            var bannerAsset = existingAssets.FirstOrDefault(a =>
                a.Status == CmsAssetStatus.Active
                && a.Kind == CmsAssetKind.Banner
                && string.Equals(a.PublicId, replacedBannerPublicId, StringComparison.Ordinal));
            if (bannerAsset is not null && !obsolete.Contains(bannerAsset))
                obsolete.Add(bannerAsset);
        }

        foreach (var asset in obsolete)
        {
            asset.Status = CmsAssetStatus.Orphaned;
            asset.UpdatedAt = DateTime.UtcNow;
        }

        // A previous cleanup may have left ORPHANED rows behind; if the new HTML
        // references them again they return to ACTIVE instead of leaking.
        foreach (var asset in existingAssets.Where(a =>
            a.Status == CmsAssetStatus.Orphaned
            && a.Kind == CmsAssetKind.Content
            && (referencedPublicIds.Contains(a.PublicId) || referencedUrls.Contains(a.Url))))
        {
            asset.Status = CmsAssetStatus.Active;
            asset.UpdatedAt = DateTime.UtcNow;
        }

        entity.Version = entity.Version + 1;
        entity.UpdatedBy = userId;
        entity.UpdatedAt = DateTime.UtcNow;

        try
        {
            await _repository.SaveChangesAsync(cancellationToken);
        }
        catch (DbUpdateException ex) when (IsSlugConflict(ex))
        {
            throw new AppException(ErrorCode.CMS_PAGE_DUPLICATED);
        }

        // New state persisted: clean obsolete assets best-effort, never before.
        foreach (var asset in obsolete)
        {
            var deleted = await TryDeleteCmsAssetAsync(entity.Id, asset.PublicId, operationId, cancellationToken);
            if (deleted)
            {
                _repository.Remove(asset);
                result.RemovedPublicIds.Add(asset.PublicId);
            }
            // On failure the row stays ORPHANED for later retry; DB state is already committed.
        }
        if (result.RemovedPublicIds.Count > 0)
            await _repository.SaveChangesAsync(cancellationToken);

        // Legacy banner publicId replaced/removed but never registered (grandfathered URL-only
        // era or external banner endpoint): only touch it when CMS ownership is proven.
        if (replacedBannerPublicId is not null
            && !existingAssets.Any(a => string.Equals(a.PublicId, replacedBannerPublicId, StringComparison.Ordinal)))
        {
            var deleted = await TryDeleteCmsAssetAsync(entity.Id, replacedBannerPublicId, operationId, cancellationToken);
            if (deleted)
                result.RemovedPublicIds.Add(replacedBannerPublicId);
            else if (CmsAssetOwnership.IsCmsOwned(replacedBannerPublicId))
                result.Warnings.Add("Không thể xóa asset banner cũ trên Cloudinary, vui lòng thử lại sau.");
        }

        _logger.LogInformation(
            "CMS page {PageId} saved with {NewCount} new assets, {RemovedCount} removed. Operation {OperationId}.",
            entity.Id, uploaded.Count, result.RemovedPublicIds.Count, operationId);
        return await GetByIdAsync(entity.Id, cancellationToken);
    }

    private static void GuardSaveMetadata(SaveCmsPageRequest request, bool isCreate)
    {
        if (isCreate && string.IsNullOrWhiteSpace(request.Slug))
            throw new Common.Exceptions.ValidationException(["Vui lòng nhập slug."]);
        if (string.IsNullOrWhiteSpace(request.Title))
            throw new Common.Exceptions.ValidationException(["Vui lòng nhập tiêu đề."]);
        if (string.IsNullOrWhiteSpace(request.Content))
            throw new Common.Exceptions.ValidationException(["Vui lòng nhập nội dung."]);
    }

    private static void GuardPendingFile(CmsPendingImageFile file, bool requireClientId)
    {
        if (requireClientId && string.IsNullOrWhiteSpace(file.ClientId))
            throw new AppException(ErrorCode.CMS_IMAGE_INVALID, ["Thiếu mã ảnh."]);
        if (string.IsNullOrWhiteSpace(file.FileName) || !CmsAssetOwnership.HasAllowedExtension(file.FileName))
            throw new AppException(ErrorCode.CMS_IMAGE_INVALID, [$"Ảnh \"{file.FileName}\" không hợp lệ. Chỉ chấp nhận JPG/PNG/WebP."]);
        if (file.Length <= 0 || file.Length > CmsAssetOwnership.MaxBytesPerFile)
            throw new AppException(ErrorCode.CMS_IMAGE_INVALID, [$"Ảnh \"{file.FileName}\" phải lớn hơn 0 và dưới 5MB."]);
    }

    private sealed record PendingUploadResult(List<CmsUploadedFileInfo> Uploaded, List<CmsFailedFileInfo> Failed);

    private async Task<PendingUploadResult> UploadPendingFilesAsync(
        string uploadNamespace,
        List<CmsPendingImageFile> contentFiles,
        CmsPendingImageFile? bannerFile,
        string operationId,
        CancellationToken cancellationToken)
    {
        var uploaded = new List<CmsUploadedFileInfo>();
        var failed = new List<CmsFailedFileInfo>();
        using var gate = new SemaphoreSlim(CmsAssetOwnership.UploadConcurrency);

        var tasks = new List<Task>();
        foreach (var file in contentFiles)
        {
            tasks.Add(UploadOneAsync(gate, uploadNamespace, "content", file, operationId, uploaded, failed, cancellationToken));
        }
        if (bannerFile is not null)
        {
            bannerFile.ClientId = $"__banner__{operationId}";
            tasks.Add(UploadOneAsync(gate, uploadNamespace, "banner", bannerFile, operationId, uploaded, failed, cancellationToken));
        }
        await Task.WhenAll(tasks);
        return new PendingUploadResult(uploaded, failed);
    }

    private async Task UploadOneAsync(
        SemaphoreSlim gate,
        string uploadNamespace,
        string kindSegment,
        CmsPendingImageFile file,
        string operationId,
        List<CmsUploadedFileInfo> uploaded,
        List<CmsFailedFileInfo> failed,
        CancellationToken cancellationToken)
    {
        await gate.WaitAsync(cancellationToken);
        try
        {
            var publicId = CmsAssetOwnership.BuildPublicId(uploadNamespace, kindSegment);
            await using var source = file.Content;
            await using var buffer = new MemoryStream();
            await source.CopyToAsync(buffer, cancellationToken);
            buffer.Position = 0;

            var upload = await _cloudinary.UploadWithPublicIdAsync(buffer, file.FileName, publicId, cancellationToken);
            var kind = kindSegment == "banner" ? CmsAssetKind.Banner : CmsAssetKind.Content;
            lock (uploaded)
            {
                uploaded.Add(new CmsUploadedFileInfo(file.ClientId, upload.Url, upload.PublicId, kind));
            }
            _logger.LogInformation(
                "CMS upload {PublicId} for operation {OperationId} succeeded.",
                upload.PublicId, operationId);
        }
        catch (AppException ex)
        {
            lock (failed)
            {
                failed.Add(new CmsFailedFileInfo(file.ClientId, file.FileName, ex.Message));
            }
            _logger.LogWarning(
                "CMS upload for file {FileName} (operation {OperationId}) failed: {Error}.",
                file.FileName, operationId, ex.Message);
        }
        catch (Exception ex)
        {
            lock (failed)
            {
                failed.Add(new CmsFailedFileInfo(file.ClientId, file.FileName, "Tải ảnh thất bại, vui lòng thử lại."));
            }
            _logger.LogWarning(
                ex, "CMS upload for file {FileName} (operation {OperationId}) threw unexpectedly.",
                file.FileName, operationId);
        }
        finally
        {
            gate.Release();
        }
    }

    private async Task CompensateUploadsAsync(int? pageId, List<string> publicIds, string operationId, CancellationToken cancellationToken)
    {
        foreach (var publicId in publicIds)
            await TryDeleteCmsAssetAsync(pageId, publicId, operationId, cancellationToken);
    }

    /// <summary>
    /// Deletes one Cloudinary asset ONLY when CMS ownership is proven.
    /// Returns false (never throws) when ownership fails or Cloudinary errors.
    /// </summary>
    private async Task<bool> TryDeleteCmsAssetAsync(int? pageId, string? publicId, string? operationId, CancellationToken cancellationToken)
    {
        if (!CmsAssetOwnership.IsCmsOwned(publicId))
        {
            _logger.LogWarning(
                "CMS page {PageId} cleanup refused for non-CMS asset {PublicId}. Operation {OperationId}.",
                pageId, publicId, operationId);
            return false;
        }
        try
        {
            await _cloudinary.DeleteAsync(publicId!, cancellationToken);
            _logger.LogInformation(
                "CMS page {PageId} deleted Cloudinary asset {PublicId}. Operation {OperationId}.",
                pageId, publicId, operationId);
            return true;
        }
        catch (Exception ex)
        {
            _logger.LogWarning(
                ex, "CMS page {PageId} failed to delete Cloudinary asset {PublicId}. Operation {OperationId}.",
                pageId, publicId, operationId);
            return false;
        }
    }

    private static IQueryable<CmsPageResponse> Project(IQueryable<CmsPage> query)
        => query.Select(x => new CmsPageResponse
        {
            Id = x.Id,
            Slug = x.Slug,
            Title = x.Title,
            Content = x.Content,
            PolicyKey = x.PolicyKey, PolicyScope = x.PolicyScope,
            EffectiveFromUtc = x.EffectiveFromUtc, EffectiveToUtc = x.EffectiveToUtc,
            SupersedesPageId = x.SupersedesPageId, ContentHash = x.ContentHash,
            ContentType = x.ContentType,
            Category = x.Category,
            Description = x.Description,
            BannerImageUrl = x.BannerImageUrl,
            BannerImagePublicId = x.BannerImagePublicId,
            DisplayOrder = x.DisplayOrder,
            Status = x.Status,
            PublishedAt = x.PublishedAt,
            Version = x.Version,
            IsActive = x.IsActive,
            UpdatedBy = x.UpdatedBy,
            CreatedAt = x.CreatedAt,
            UpdatedAt = x.UpdatedAt
        });

    private static void ApplyPolicyMetadata(CmsPage entity, CmsPolicyMetadata request, bool create)
    {
        if (!create && !request.UpdatePolicyMetadata && request.PolicyKey == null && request.PolicyScope == null
            && request.EffectiveFromUtc == null && request.EffectiveToUtc == null && request.SupersedesPageId == null) return;
        var scope = request.PolicyScope?.Trim().ToLowerInvariant() ?? "public";
        if (scope is not ("public" or "customer" or "owner") || request.PolicyKey?.Length > 128
            || (request.EffectiveFromUtc.HasValue && request.EffectiveToUtc <= request.EffectiveFromUtc)
            || request.EffectiveFromUtc?.Kind == DateTimeKind.Unspecified || request.EffectiveToUtc?.Kind == DateTimeKind.Unspecified
            || request.SupersedesPageId is <= 0
            || request.SupersedesPageId == entity.Id && entity.Id != 0)
            throw new MoveVN.Application.Common.Exceptions.ValidationException(["Phạm vi hoặc thời gian hiệu lực chính sách không hợp lệ."]);
        entity.PolicyKey = string.IsNullOrWhiteSpace(request.PolicyKey) ? null : request.PolicyKey.Trim();
        entity.PolicyScope = scope;
        entity.EffectiveFromUtc = request.EffectiveFromUtc?.ToUniversalTime();
        entity.EffectiveToUtc = request.EffectiveToUtc?.ToUniversalTime();
        entity.SupersedesPageId = request.SupersedesPageId;
    }

    private static void ApplyStatusTransition(CmsPage entity, string? requestedStatus, bool legacyIsActive)
    {
        if (requestedStatus is not null)
        {
            var wasPublished = entity.Status == CmsPageStatus.Published;
            entity.Status = requestedStatus;
            entity.IsActive = requestedStatus == CmsPageStatus.Published;
            // Genuine (re)publish event: entering PUBLISHED from another status.
            // Ordinary content updates while staying PUBLISHED keep the original date.
            if (entity.IsActive && (!wasPublished || entity.PublishedAt is null))
                entity.PublishedAt = DateTime.UtcNow;
            return;
        }

        entity.IsActive = legacyIsActive;
        if (legacyIsActive && entity.Status != CmsPageStatus.Published)
            entity.Status = CmsPageStatus.Published;
        else if (!legacyIsActive && entity.Status == CmsPageStatus.Published)
            entity.Status = CmsPageStatus.Draft;

        if (entity.IsActive)
            entity.PublishedAt ??= DateTime.UtcNow;
    }

    private static void GuardValidCombination(string? contentType, string? category)
    {
        if (CmsCategoryMatrix.IsValidCombination(contentType, category))
            return;
        var type = string.IsNullOrWhiteSpace(contentType) ? "(trống)" : contentType.Trim().ToUpperInvariant();
        var cat = string.IsNullOrWhiteSpace(category) ? "(trống)" : category.Trim().ToUpperInvariant();
        throw new AppException(ErrorCode.CMS_INVALID_COMBINATION,
            [$"Category '{cat}' không hợp lệ với ContentType '{type}'. {type} chỉ chấp nhận: {CmsCategoryMatrix.DescribeAllowed(type)}."]);
    }

    private static string? NormalizeContentType(string? value)
        => value is null ? null : value.Trim().ToUpperInvariant();

    private static string? NormalizeCategory(string? value)
        => value is null ? null : value.Trim().ToUpperInvariant();

    private static string? NormalizeStatus(string? value)
        => value is null ? null : value.Trim().ToUpperInvariant();

    private static bool IsSlugConflict(DbUpdateException ex)
    {
    // Only treat IX_CmsPages_Slug unique violations (PostgreSQL 23505) as slug conflicts.
    // Any other DbUpdateException (FK, NOT NULL, other tables) must NOT be misreported.
        var message = ex.GetBaseException().Message;
        return message.Contains("23505", StringComparison.OrdinalIgnoreCase)
            || message.Contains("IX_CmsPages_Slug", StringComparison.OrdinalIgnoreCase);
    }
}
