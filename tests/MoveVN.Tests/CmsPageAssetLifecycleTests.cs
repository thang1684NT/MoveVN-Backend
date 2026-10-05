using FluentAssertions;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Logging.Abstractions;
using MoveVN.Application.Common.Errors;
using MoveVN.Application.Common.Exceptions;
using MoveVN.Application.Common.Interfaces;
using MoveVN.Application.Modules.CmsPages.DTOs;
using MoveVN.Application.Modules.CmsPages.Services;
using MoveVN.Domain.Entities;
using MoveVN.Infrastructure.Persistence;
using MoveVN.Infrastructure.Persistence.Repositories;

namespace MoveVN.Tests;

public sealed class FakeCmsCloudinaryService : ICloudinaryService
{
    public List<string> UploadedPublicIds { get; } = [];
    public List<string> DeletedPublicIds { get; } = [];
    public HashSet<string> FailUploadFileNames { get; } = new(StringComparer.OrdinalIgnoreCase);
    public HashSet<string> FailDeletePublicIds { get; } = new(StringComparer.Ordinal);

    public int UploadCount => UploadedPublicIds.Count;

    public Task<CloudinaryUploadResult> UploadAsync(Stream fileStream, string fileName, string folder, CancellationToken cancellationToken = default)
        => throw new NotImplementedException("CMS lifecycle must use explicit publicIds.");

    public Task<CloudinaryUploadResult> UploadWithPublicIdAsync(Stream fileStream, string fileName, string publicId, CancellationToken cancellationToken = default)
    {
        if (FailUploadFileNames.Contains(fileName))
            throw new AppException(ErrorCode.CLOUDINARY_UPLOAD_FAILED, ["Simulated upload failure."]);
        UploadedPublicIds.Add(publicId);
        return Task.FromResult(new CloudinaryUploadResult(
            publicId, $"https://res.cloudinary.com/demo/image/upload/{publicId}", 800, 600, 1234));
    }

    public Task<string> GetSignedUrlAsync(string publicId, int expiryMinutes = 60)
        => throw new NotImplementedException();

    public Task DeleteAsync(string publicId, CancellationToken cancellationToken = default)
    {
        if (FailDeletePublicIds.Contains(publicId))
            throw new AppException(ErrorCode.CLOUDINARY_DELETE_FAILED, ["Simulated delete failure."]);
        DeletedPublicIds.Add(publicId);
        return Task.CompletedTask;
    }
}

public class CmsPageAssetLifecycleTests
{
    private static AppDbContext CreateContext()
        => new(new DbContextOptionsBuilder<AppDbContext>()
            .UseInMemoryDatabase(Guid.NewGuid().ToString())
            .Options);

    private static (CmsPageService Service, FakeCmsCloudinaryService Cloudinary) CreateService(AppDbContext context)
    {
        var cloudinary = new FakeCmsCloudinaryService();
        return (new CmsPageService(new VehicleCatalogRepository(context), cloudinary, NullLogger<CmsPageService>.Instance), cloudinary);
    }

    private static CmsPendingImageFile ImageFile(string clientId, string fileName = "a.jpg")
        => new()
        {
            ClientId = clientId,
            FileName = fileName,
            ContentType = "image/jpeg",
            Length = 3,
            Content = new MemoryStream([1, 2, 3])
        };

    private static string ImgMarker(string clientId) => $"<img src=\"cms-pending-image://{clientId}\">";

    private static SaveCmsPageRequest CreateSaveRequest(string slug, string content, List<CmsPendingImageFile>? files = null)
        => new()
        {
            Slug = slug,
            Title = "Lifecycle page",
            Content = content,
            ContentType = "GUIDE",
            Category = "GENERAL",
            Status = "PUBLISHED",
            BannerMode = CmsBannerSaveMode.Keep,
            ContentFiles = files ?? []
        };

    [Fact]
    public async Task Save_Create_ZeroImages_MakesNoUpload()
    {
        var context = CreateContext();
        var (service, cloudinary) = CreateService(context);

        var result = await service.SaveWithImagesAsync(
            CreateSaveRequest("zero-images", "<p>No images here.</p>"), userId: 1);

        cloudinary.UploadCount.Should().Be(0);
        result.UploadedFiles.Should().BeEmpty();
        result.FailedFiles.Should().BeEmpty();
        result.Page.Slug.Should().Be("zero-images");
        context.CmsAssets.Count().Should().Be(0);
    }

    [Fact]
    public async Task Save_Create_OneImage_RegistersStagingAsset()
    {
        var context = CreateContext();
        var (service, cloudinary) = CreateService(context);

        var result = await service.SaveWithImagesAsync(
            CreateSaveRequest("one-image", $"<p>Hi</p>{ImgMarker("c1")}", [ImageFile("c1")]), userId: 1);

        cloudinary.UploadCount.Should().Be(1);
        var uploaded = result.UploadedFiles.Should().ContainSingle().Subject;
        uploaded.PublicId.Should().StartWith("movevn/cms/staging/");
        uploaded.Kind.Should().Be(CmsAssetKind.Content);
        result.Page.Content.Should().Contain(uploaded.Url);
        result.Page.Content.Should().NotContain("cms-pending-image://");
        var asset = context.CmsAssets.Should().ContainSingle().Subject;
        asset.CmsPageId.Should().Be(result.Page.Id);
        asset.PublicId.Should().Be(uploaded.PublicId);
        asset.Status.Should().Be(CmsAssetStatus.Active);
    }

    [Fact]
    public async Task Save_Create_TenImages_AllRegistered()
    {
        var context = CreateContext();
        var (service, cloudinary) = CreateService(context);

        var files = Enumerable.Range(1, 10).Select(i => ImageFile($"c{i}", $"img{i}.png")).ToList();
        var content = string.Concat(Enumerable.Range(1, 10).Select(i => $"<p>Step {i}</p>{ImgMarker($"c{i}")}"));
        var result = await service.SaveWithImagesAsync(CreateSaveRequest("ten-images", content, files), userId: 1);

        cloudinary.UploadCount.Should().Be(10);
        result.UploadedFiles.Should().HaveCount(10);
        result.FailedFiles.Should().BeEmpty();
        result.Page.Content.Should().NotContain("cms-pending-image://");
        context.CmsAssets.Count().Should().Be(10);
    }

    [Fact]
    public async Task Save_Create_UploadFailure_ReportsPartialAndStripsMarker()
    {
        var context = CreateContext();
        var (service, cloudinary) = CreateService(context);
        cloudinary.FailUploadFileNames.Add("b.jpg");

        var result = await service.SaveWithImagesAsync(
            CreateSaveRequest("partial-fail",
                $"{ImgMarker("c1")}{ImgMarker("c2")}{ImgMarker("c3")}",
                [ImageFile("c1"), ImageFile("c2", "b.jpg"), ImageFile("c3")]),
            userId: 1);

        result.UploadedFiles.Should().HaveCount(2);
        var failed = result.FailedFiles.Should().ContainSingle().Subject;
        failed.ClientId.Should().Be("c2");
        failed.FileName.Should().Be("b.jpg");
        result.Warnings.Should().NotBeEmpty();
        result.Page.Content.Should().NotContain("cms-pending-image://c2");
        result.Page.Content.Should().Contain(result.UploadedFiles[0].Url);
        context.CmsAssets.Count().Should().Be(2);
    }

    [Fact]
    public async Task Save_Create_DuplicateSlug_CompensatesStagedUploads()
    {
        var context = CreateContext();
        var (service, cloudinary) = CreateService(context);
        await service.CreateAsync(new CreateCmsPageRequest
        {
            Slug = "dupe-slug", Title = "Existing", Content = "<p>x</p>", Status = "PUBLISHED"
        }, userId: 1);

        var act = () => service.SaveWithImagesAsync(
            CreateSaveRequest("dupe-slug", ImgMarker("c1"), [ImageFile("c1")]), userId: 1);

        (await act.Should().ThrowAsync<AppException>())
            .Which.ErrorCode.Should().Be(ErrorCode.CMS_PAGE_DUPLICATED);
        cloudinary.UploadCount.Should().Be(1);
        cloudinary.DeletedPublicIds.Should().ContainSingle()
            .Which.Should().StartWith("movevn/cms/staging/");
        context.CmsAssets.Should().BeEmpty();
    }

    [Fact]
    public async Task Save_Create_UnreferencedFile_IsSkippedWithoutUpload()
    {
        var context = CreateContext();
        var (service, cloudinary) = CreateService(context);

        var result = await service.SaveWithImagesAsync(
            CreateSaveRequest("stray-file", ImgMarker("c1"), [ImageFile("c1"), ImageFile("stray", "stray.jpg")]), userId: 1);

        cloudinary.UploadCount.Should().Be(1);
        result.Warnings.Should().Contain(w => w.Contains("stray.jpg"));
        context.CmsAssets.Count().Should().Be(1);
    }

    [Fact]
    public async Task Save_Create_UnknownMarker_IsStripped()
    {
        var context = CreateContext();
        var (service, _) = CreateService(context);

        var result = await service.SaveWithImagesAsync(
            CreateSaveRequest("ghost-marker", "<p>A</p><img src=\"cms-pending-image://ghost\">"), userId: 1);

        result.Page.Content.Should().NotContain("cms-pending-image://");
        result.Warnings.Should().NotBeEmpty();
    }

    [Fact]
    public async Task Save_Update_AddImage_UploadsToPageNamespaceAndKeepsExisting()
    {
        var context = CreateContext();
        var (service, cloudinary) = CreateService(context);
        var created = await service.SaveWithImagesAsync(
            CreateSaveRequest("add-image", ImgMarker("c1"), [ImageFile("c1")]), userId: 1);
        var existingUrl = created.UploadedFiles[0].Url;

        var updated = await service.SaveWithImagesAsync(new SaveCmsPageRequest
        {
            Id = created.Page.Id,
            Title = "Lifecycle page",
            Content = $"<p>Keep</p><img src=\"{existingUrl}\">{ImgMarker("c2")}",
            ContentType = "GUIDE",
            Category = "GENERAL",
            Status = "PUBLISHED",
            BannerMode = CmsBannerSaveMode.Keep,
            ExpectedVersion = created.Page.Version,
            ContentFiles = [ImageFile("c2")]
        }, userId: 1);

        var added = updated.UploadedFiles.Should().ContainSingle().Subject;
        added.PublicId.Should().StartWith($"movevn/cms/{created.Page.Id}/");
        cloudinary.DeletedPublicIds.Should().BeEmpty();
        updated.Page.Content.Should().Contain(existingUrl).And.Contain(added.Url);
        context.CmsAssets.Count().Should().Be(2);
    }

    [Fact]
    public async Task Save_Update_RemoveImage_DeletesAfterPersist()
    {
        var context = CreateContext();
        var (service, cloudinary) = CreateService(context);
        var created = await service.SaveWithImagesAsync(
            CreateSaveRequest("remove-image", $"{ImgMarker("c1")}{ImgMarker("c2")}", [ImageFile("c1"), ImageFile("c2")]),
            userId: 1);
        var keepUrl = created.UploadedFiles[0].Url;
        var removedPublicId = created.UploadedFiles[1].PublicId;

        var updated = await service.SaveWithImagesAsync(new SaveCmsPageRequest
        {
            Id = created.Page.Id,
            Title = "Lifecycle page",
            Content = $"<p>Keep</p><img src=\"{keepUrl}\">",
            ContentType = "GUIDE",
            Category = "GENERAL",
            Status = "PUBLISHED",
            BannerMode = CmsBannerSaveMode.Keep,
            ExpectedVersion = created.Page.Version
        }, userId: 1);

        cloudinary.DeletedPublicIds.Should().ContainSingle().Which.Should().Be(removedPublicId);
        updated.RemovedPublicIds.Should().ContainSingle().Which.Should().Be(removedPublicId);
        context.CmsAssets.Select(a => a.PublicId).Should().NotContain(removedPublicId);
        context.CmsAssets.Count().Should().Be(1);
    }

    [Fact]
    public async Task Save_Update_VersionConflict_MakesNoUploadAndKeepsAssets()
    {
        var context = CreateContext();
        var (service, cloudinary) = CreateService(context);
        var created = await service.SaveWithImagesAsync(
            CreateSaveRequest("conflict-page", ImgMarker("c1"), [ImageFile("c1")]), userId: 1);
        var uploadsBefore = cloudinary.UploadCount;

        var act = () => service.SaveWithImagesAsync(new SaveCmsPageRequest
        {
            Id = created.Page.Id,
            Title = "Lifecycle page",
            Content = $"{created.UploadedFiles[0].Url}{ImgMarker("c2")}",
            ContentType = "GUIDE",
            Category = "GENERAL",
            Status = "PUBLISHED",
            BannerMode = CmsBannerSaveMode.Keep,
            ExpectedVersion = created.Page.Version + 99,
            ContentFiles = [ImageFile("c2")]
        }, userId: 1);

        (await act.Should().ThrowAsync<AppException>())
            .Which.ErrorCode.Should().Be(ErrorCode.CMS_PAGE_VERSION_CONFLICT);
        cloudinary.UploadCount.Should().Be(uploadsBefore);
        cloudinary.DeletedPublicIds.Should().BeEmpty();
        context.CmsAssets.Count().Should().Be(1);
    }

    [Fact]
    public async Task Save_Update_ReplaceBanner_DeletesOldAfterCommit()
    {
        var context = CreateContext();
        var (service, cloudinary) = CreateService(context);
        var created = await service.SaveWithImagesAsync(new SaveCmsPageRequest
        {
            Slug = "banner-page",
            Title = "Lifecycle page",
            Content = "<p>Body</p>",
            ContentType = "GUIDE",
            Category = "GENERAL",
            Status = "PUBLISHED",
            BannerMode = CmsBannerSaveMode.Upload,
            BannerFile = ImageFile("banner-ignored", "banner1.jpg")
        }, userId: 1);
        var oldBanner = created.UploadedFiles.Should().ContainSingle().Subject;
        oldBanner.Kind.Should().Be(CmsAssetKind.Banner);
        created.Page.BannerImagePublicId.Should().Be(oldBanner.PublicId);

        var updated = await service.SaveWithImagesAsync(new SaveCmsPageRequest
        {
            Id = created.Page.Id,
            Title = "Lifecycle page",
            Content = "<p>Body</p>",
            ContentType = "GUIDE",
            Category = "GENERAL",
            Status = "PUBLISHED",
            BannerMode = CmsBannerSaveMode.Upload,
            ExpectedVersion = created.Page.Version,
            BannerFile = ImageFile("banner-ignored-2", "banner2.jpg")
        }, userId: 1);

        cloudinary.DeletedPublicIds.Should().ContainSingle().Which.Should().Be(oldBanner.PublicId);
        updated.RemovedPublicIds.Should().Contain(oldBanner.PublicId);
        var current = updated.UploadedFiles.Should().ContainSingle().Subject;
        updated.Page.BannerImagePublicId.Should().Be(current.PublicId);
        updated.Page.BannerImageUrl.Should().Be(current.Url);
        context.CmsAssets.Select(a => a.PublicId).Should().NotContain(oldBanner.PublicId);
    }

    [Fact]
    public async Task Save_Update_LegacyNonCmsBanner_IsNeverDeleted()
    {
        var context = CreateContext();
        var (service, _) = CreateService(context);
        var seeded = new CmsPage
        {
            Slug = "legacy-banner",
            Title = "Legacy",
            Content = "<p>Body</p>",
            ContentType = "GUIDE",
            Category = "GENERAL",
            Status = CmsPageStatus.Published,
            IsActive = true,
            BannerImageUrl = "https://res.cloudinary.com/demo/image/upload/movevn/banners/legacy",
            BannerImagePublicId = "movevn/banners/legacy",
            UpdatedBy = 1,
            CreatedAt = DateTime.UtcNow,
            UpdatedAt = DateTime.UtcNow
        };
        context.CmsPages.Add(seeded);
        await context.SaveChangesAsync();
        var (_, cloudinary2) = CreateService(context);

        var updated = await context.CmsPages.FirstAsync(x => x.Id == seeded.Id);
        var service2 = new CmsPageService(new VehicleCatalogRepository(context), cloudinary2, NullLogger<CmsPageService>.Instance);
        var result = await service2.SaveWithImagesAsync(new SaveCmsPageRequest
        {
            Id = updated.Id,
            Title = "Legacy",
            Content = "<p>Body</p>",
            ContentType = "GUIDE",
            Category = "GENERAL",
            Status = "PUBLISHED",
            BannerMode = CmsBannerSaveMode.Remove,
            ExpectedVersion = 1
        }, userId: 1);

        cloudinary2.DeletedPublicIds.Should().NotContain("movevn/banners/legacy");
        result.RemovedPublicIds.Should().NotContain("movevn/banners/legacy");
        result.Page.BannerImageUrl.Should().BeNull();
    }

    [Fact]
    public async Task Save_Delete_PageWithAssets_DeletesOnlyOwnedAssets()
    {
        var context = CreateContext();
        var (service, cloudinary) = CreateService(context);
        var created = await service.SaveWithImagesAsync(new SaveCmsPageRequest
        {
            Slug = "delete-me",
            Title = "Lifecycle page",
            Content = $"{ImgMarker("c1")}{ImgMarker("c2")}",
            ContentType = "GUIDE",
            Category = "GENERAL",
            Status = "PUBLISHED",
            BannerMode = CmsBannerSaveMode.Upload,
            BannerFile = ImageFile("b", "banner.jpg"),
            ContentFiles = [ImageFile("c1"), ImageFile("c2")]
        }, userId: 1);
        var owned = created.UploadedFiles.Select(f => f.PublicId).ToHashSet();

        await service.DeleteAsync(created.Page.Id);

        cloudinary.DeletedPublicIds.Should().BeEquivalentTo(owned);
        context.CmsPages.Should().BeEmpty();
        context.CmsAssets.Should().BeEmpty();
    }

    [Fact]
    public async Task Save_Delete_CloudinaryFailure_KeepsDbDeleted()
    {
        var context = CreateContext();
        var (service, cloudinary) = CreateService(context);
        var created = await service.SaveWithImagesAsync(
            CreateSaveRequest("delete-fail", ImgMarker("c1"), [ImageFile("c1")]), userId: 1);
        cloudinary.FailDeletePublicIds.Add(created.UploadedFiles[0].PublicId);

        await service.DeleteAsync(created.Page.Id);

        context.CmsPages.Should().BeEmpty();
        cloudinary.DeletedPublicIds.Should().BeEmpty();
    }

    [Fact]
    public async Task Save_Update_RemoveImage_DeleteFailure_KeepsOrphanedRow()
    {
        var context = CreateContext();
        var (service, cloudinary) = CreateService(context);
        var created = await service.SaveWithImagesAsync(
            CreateSaveRequest("orphan-row", $"{ImgMarker("c1")}{ImgMarker("c2")}", [ImageFile("c1"), ImageFile("c2")]),
            userId: 1);
        var removedPublicId = created.UploadedFiles[1].PublicId;
        cloudinary.FailDeletePublicIds.Add(removedPublicId);

        var updated = await service.SaveWithImagesAsync(new SaveCmsPageRequest
        {
            Id = created.Page.Id,
            Title = "Lifecycle page",
            Content = $"<img src=\"{created.UploadedFiles[0].Url}\">",
            ContentType = "GUIDE",
            Category = "GENERAL",
            Status = "PUBLISHED",
            BannerMode = CmsBannerSaveMode.Keep,
            ExpectedVersion = created.Page.Version
        }, userId: 1);

        updated.RemovedPublicIds.Should().BeEmpty();
        var row = context.CmsAssets.Single(a => a.PublicId == removedPublicId);
        row.Status.Should().Be(CmsAssetStatus.Orphaned);
    }

    [Fact]
    public async Task Save_TooManyImages_RejectedBeforeAnyUpload()
    {
        var context = CreateContext();
        var (service, cloudinary) = CreateService(context);
        var files = Enumerable.Range(1, 101).Select(i => ImageFile($"c{i}")).ToList();

        var act = () => service.SaveWithImagesAsync(
            CreateSaveRequest("too-many", "<p>x</p>", files), userId: 1);

        (await act.Should().ThrowAsync<AppException>())
            .Which.ErrorCode.Should().Be(ErrorCode.CMS_TOO_MANY_IMAGES);
        cloudinary.UploadCount.Should().Be(0);
    }

    [Fact]
    public async Task Save_InvalidExtension_RejectedBeforeAnyUpload()
    {
        var context = CreateContext();
        var (service, cloudinary) = CreateService(context);

        var act = () => service.SaveWithImagesAsync(
            CreateSaveRequest("bad-ext", ImgMarker("c1"), [ImageFile("c1", "evil.exe")]), userId: 1);

        (await act.Should().ThrowAsync<AppException>())
            .Which.ErrorCode.Should().Be(ErrorCode.CMS_IMAGE_INVALID);
        cloudinary.UploadCount.Should().Be(0);
    }

    [Theory]
    [InlineData("movevn/cms/123/content/abc", true)]
    [InlineData("movevn/cms/staging/op1/abc", true)]
    [InlineData("movevn/banners/abc", false)]
    [InlineData("movevn/vehicles/1/images/abc", false)]
    [InlineData("movevn/users/1/avatar/abc", false)]
    [InlineData("movevn/private/identity/1/front", false)]
    [InlineData("movevn/cms", false)]
    [InlineData("", false)]
    public void OwnershipGuard_AcceptsOnlyCmsNamespace(string publicId, bool expected)
    {
        CmsAssetOwnership.IsCmsOwned(publicId).Should().Be(expected);
    }

    [Fact]
    public void OwnershipGuard_RejectsNull()
    {
        CmsAssetOwnership.IsCmsOwned(null).Should().BeFalse();
    }
}

