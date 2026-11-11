using FluentAssertions;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Logging.Abstractions;
using MoveVN.Application.Common.Errors;
using MoveVN.Application.Common.Exceptions;
using MoveVN.Application.Common.Interfaces;
using MoveVN.Application.Modules.CmsPages.DTOs;
using MoveVN.Application.Modules.CmsPages.Services;
using MoveVN.Application.Modules.CmsPages.Validators;
using MoveVN.Domain.Entities;
using MoveVN.Infrastructure.Persistence;
using MoveVN.Infrastructure.Persistence.Repositories;

namespace MoveVN.Tests;

public class CmsPageServiceTests
{
    private static AppDbContext CreateContext()
        => new(new DbContextOptionsBuilder<AppDbContext>()
            .UseInMemoryDatabase(Guid.NewGuid().ToString())
            .Options);

    private static CmsPageService CreateService(AppDbContext context)
        => new(new VehicleCatalogRepository(context), new FakeCmsCloudinaryService(), NullLogger<CmsPageService>.Instance);

    private static CreateCmsPageRequest ValidCreateRequest(string slug = "huong-dan-thanh-toan") => new()
    {
        Slug = slug,
        Title = "H\u01B0\u1EDBng d\u1EABn thanh to\u00E1n",
        Content = "[]",
        ContentType = "GUIDE",
        Category = "GENERAL",
        Description = "M\u00F4 t\u1EA3 ng\u1EAFn",
        BannerImageUrl = "https://example.test/banner.png",
        DisplayOrder = 5,
        Status = "PUBLISHED"
    };

    [Fact]
    public void CreateValidator_AcceptsValidV2Fields()
    {
        var result = new CreateCmsPageRequestValidator().Validate(ValidCreateRequest());
        result.IsValid.Should().BeTrue();
    }

    [Fact]
    public void CreateValidator_AcceptsLowercaseWhitelistValues()
    {
        var request = ValidCreateRequest();
        request.ContentType = "guide";
        request.Category = "general";
        request.Status = "draft";
        var result = new CreateCmsPageRequestValidator().Validate(request);
        result.IsValid.Should().BeTrue();
    }

    [Theory]
    [InlineData("FAQ", "OWNER")]
    [InlineData("FAQ", "CUSTOMER")]
    [InlineData("faq", "owner")]
    public void CreateValidator_AcceptsFaqOwnerCustomer(string contentType, string category)
    {
        var request = ValidCreateRequest();
        request.ContentType = contentType;
        request.Category = category;
        new CreateCmsPageRequestValidator().Validate(request).IsValid.Should().BeTrue();
    }

    [Theory]
    [InlineData("WRONG", "HELP", "PUBLISHED", 0)]
    [InlineData("ANNOUNCEMENT", "HELP", "PUBLISHED", 0)]
    [InlineData("ARCHIVED", "HELP", "PUBLISHED", 0)]
    [InlineData("GUIDE", "WRONG", "PUBLISHED", 0)]
    [InlineData("GUIDE", "HELP", "WRONG", 0)]
    [InlineData("GUIDE", "HELP", "PUBLISHED", -1)]
    public void CreateValidator_RejectsInvalidV2Fields(string contentType, string category, string status, int displayOrder)
    {
        var request = ValidCreateRequest();
        request.ContentType = contentType;
        request.Category = category;
        request.Status = status;
        request.DisplayOrder = displayOrder;
        var result = new CreateCmsPageRequestValidator().Validate(request);
        result.IsValid.Should().BeFalse();
    }

    [Fact]
    public void CreateValidator_RejectsInvalidBannerUrl()
    {
        var request = ValidCreateRequest();
        request.BannerImageUrl = "javascript:alert(1)";
        var result = new CreateCmsPageRequestValidator().Validate(request);
        result.IsValid.Should().BeFalse();
    }

    [Fact]
    public void UpdateValidator_RejectsInvalidStatusAndNegativeOrder()
    {
        var result = new UpdateCmsPageRequestValidator().Validate(new UpdateCmsPageRequest
        {
            Title = "T",
            Content = "[]",
            Status = "WRONG",
            DisplayOrder = -1
        });
        result.IsValid.Should().BeFalse();
    }

    [Fact]
    public async Task Create_MapsV2Fields()
    {
        await using var context = CreateContext();
        var service = CreateService(context);

        var response = await service.CreateAsync(ValidCreateRequest(), 99);

        response.Slug.Should().Be("huong-dan-thanh-toan");
        response.ContentType.Should().Be("GUIDE");
        response.Category.Should().Be("GENERAL");
        response.Description.Should().Be("M\u00F4 t\u1EA3 ng\u1EAFn");
        response.BannerImageUrl.Should().Be("https://example.test/banner.png");
        response.DisplayOrder.Should().Be(5);
        response.Status.Should().Be("PUBLISHED");
        response.PublishedAt.Should().NotBeNull();
        response.IsActive.Should().BeTrue();
        response.Version.Should().Be(1);
    }

    [Fact]
    public async Task Create_WithoutV2Fields_UsesPublishedDefaults()
    {
        await using var context = CreateContext();
        var service = CreateService(context);

        var response = await service.CreateAsync(new CreateCmsPageRequest
        {
            Slug = "legacy-page",
            Title = "Legacy",
            Content = "[]"
        }, 0);

        response.Status.Should().Be("PUBLISHED");
        response.IsActive.Should().BeTrue();
        response.DisplayOrder.Should().Be(0);
        response.PublishedAt.Should().NotBeNull();
        response.ContentType.Should().BeNull();
    }

    [Fact]
    public async Task Create_Draft_IsHiddenFromPublic()
    {
        await using var context = CreateContext();
        var service = CreateService(context);
        var request = ValidCreateRequest("draft-page");
        request.Status = "DRAFT";

        var response = await service.CreateAsync(request, 0);

        response.Status.Should().Be("DRAFT");
        response.IsActive.Should().BeFalse();
        response.PublishedAt.Should().BeNull();
        (await service.GetBySlugAsync("draft-page", lang: null)).Should().BeNull();
        (await service.GetNavigationAsync()).Should().BeEmpty();
    }

    [Fact]
    public async Task Create_DuplicateSlug_ThrowsDuplicated()
    {
        await using var context = CreateContext();
        var service = CreateService(context);
        await service.CreateAsync(ValidCreateRequest(), 0);

        var act = () => service.CreateAsync(ValidCreateRequest(), 0);
        Assert.Same(ErrorCode.CMS_PAGE_DUPLICATED, (await Assert.ThrowsAsync<AppException>(act)).ErrorCode);
    }

    [Fact]
    public async Task Update_StaleExpectedVersion_ThrowsConflict()
    {
        await using var context = CreateContext();
        var service = CreateService(context);
        var created = await service.CreateAsync(ValidCreateRequest(), 0);

        var act = () => service.UpdateAsync(created.Id, new UpdateCmsPageRequest
        {
            Title = "New",
            Content = "[]",
            IsActive = true,
            ExpectedVersion = created.Version + 100
        }, 0);
        var ex = await Assert.ThrowsAsync<AppException>(act);
        Assert.Same(ErrorCode.CMS_PAGE_VERSION_CONFLICT, ex.ErrorCode);
        Assert.Same("CMS_11003", ex.ErrorCode.Code);
    }

    [Fact]
    public async Task Update_MatchingExpectedVersion_SucceedsAndBumpsVersion()
    {
        await using var context = CreateContext();
        var service = CreateService(context);
        var created = await service.CreateAsync(ValidCreateRequest(), 0);

        var updated = await service.UpdateAsync(created.Id, new UpdateCmsPageRequest
        {
            Title = "New",
            Content = "[]",
            IsActive = true,
            ExpectedVersion = created.Version
        }, 0);

        updated.Version.Should().Be(created.Version + 1);
        updated.Title.Should().Be("New");
    }

    [Fact]
    public async Task Update_StatusDraft_DualWritesIsActiveFalse()
    {
        await using var context = CreateContext();
        var service = CreateService(context);
        var created = await service.CreateAsync(ValidCreateRequest(), 0);

        var updated = await service.UpdateAsync(created.Id, new UpdateCmsPageRequest
        {
            Title = "T",
            Content = "[]",
            IsActive = true,
            Status = "DRAFT"
        }, 0);

        updated.Status.Should().Be("DRAFT");
        updated.IsActive.Should().BeFalse();
        (await service.GetBySlugAsync(created.Slug, lang: null)).Should().BeNull();
    }

    [Fact]
    public async Task Update_LegacyIsActiveToggle_SyncsStatus()
    {
        await using var context = CreateContext();
        var service = CreateService(context);
        var created = await service.CreateAsync(ValidCreateRequest(), 0);

        var hidden = await service.UpdateAsync(created.Id, new UpdateCmsPageRequest
        {
            Title = "T",
            Content = "[]",
            IsActive = false
        }, 0);
        hidden.Status.Should().Be("DRAFT");

        var shown = await service.UpdateAsync(created.Id, new UpdateCmsPageRequest
        {
            Title = "T",
            Content = "[]",
            IsActive = true
        }, 0);
        shown.Status.Should().Be("PUBLISHED");
    }

    [Fact]
    public async Task GetNavigation_OrdersByDisplayOrder()
    {
        await using var context = CreateContext();
        var service = CreateService(context);
        await service.CreateAsync(ValidCreateRequest("page-b"), 0);

        var requestA = ValidCreateRequest("page-a");
        requestA.DisplayOrder = 1;
        await service.CreateAsync(requestA, 0);

        var nav = await service.GetNavigationAsync();
        nav.Select(x => x.Slug).Should().ContainInOrder("page-a", "page-b");
    }

    [Fact]
    public async Task Seed_SameContentTwice_VersionUnchanged()
    {
        await using var context = CreateContext();
        var initializer = new DbInitializer(context, null!, null!);

        await initializer.SeedCmsPagesAsync();
        var first = await context.CmsPages.AsNoTracking().OrderBy(x => x.Id).ToListAsync();

        await initializer.SeedCmsPagesAsync();
        var second = await context.CmsPages.AsNoTracking().OrderBy(x => x.Id).ToListAsync();

        second.Select(x => x.Version).Should().Equal(first.Select(x => x.Version));
        second.Select(x => x.Title).Should().Equal(first.Select(x => x.Title));
    }

    [Fact]
    public async Task Seed_ChangedContent_BumpsVersionAndRestoresContent()
    {
        await using var context = CreateContext();
        var initializer = new DbInitializer(context, null!, null!);

        await initializer.SeedCmsPagesAsync();
        var before = await context.CmsPages.SingleAsync(x => x.Slug == "privacy-policy");
        var versionBefore = before.Version;

        before.Content = "tampered";
        await context.SaveChangesAsync();
        // Both the direct edit and the restoration are independently auditable immutable revisions.
        before.Version.Should().Be(versionBefore + 1);
        await initializer.SeedCmsPagesAsync();

        var after = await context.CmsPages.SingleAsync(x => x.Slug == "privacy-policy");
        after.Version.Should().Be(versionBefore + 2);
        after.Content.Should().NotBe("tampered");
    }

    [Fact]
    public async Task Seed_PreservesAdminMetadata()
    {
        await using var context = CreateContext();
        var initializer = new DbInitializer(context, null!, null!);

        await initializer.SeedCmsPagesAsync();
        var page = await context.CmsPages.SingleAsync(x => x.Slug == "privacy-policy");
        page.Title = "Admin edited title";
        page.DisplayOrder = 999;
        await context.SaveChangesAsync();

        await initializer.SeedCmsPagesAsync();

        var after = await context.CmsPages.SingleAsync(x => x.Slug == "privacy-policy");
        after.Title.Should().Be("Admin edited title");
        after.DisplayOrder.Should().Be(999);
    }

    [Theory]
    [InlineData("DRAFT", false, false)]
    [InlineData("DRAFT", true, false)]
    [InlineData("ARCHIVED", false, false)]
    [InlineData("ARCHIVED", true, false)]
    [InlineData("PUBLISHED", false, false)]
    [InlineData("PUBLISHED", true, true)]
    public async Task PublicVisibility_Matrix(string status, bool isActive, bool expectedVisible)
    {
        await using var context = CreateContext();
        context.CmsPages.Add(new CmsPage
        {
            Slug = "matrix-page",
            Title = "Matrix",
            Content = "[]",
            Status = status,
            IsActive = isActive
        });
        await context.SaveChangesAsync();
        var service = CreateService(context);

        var bySlug = await service.GetBySlugAsync("matrix-page", lang: null);
        var nav = await service.GetNavigationAsync();

        if (expectedVisible)
        {
            bySlug.Should().NotBeNull();
            nav.Should().ContainSingle(x => x.Slug == "matrix-page");
        }
        else
        {
            bySlug.Should().BeNull();
            nav.Should().BeEmpty();
        }
    }

    [Fact]
    public async Task Create_MixedCaseSlug_NormalizedAndDuplicateDetected()
    {
        await using var context = CreateContext();
        var service = CreateService(context);

        var created = await service.CreateAsync(new CreateCmsPageRequest
        {
            Slug = "MiXeD-Case-Page",
            Title = "T",
            Content = "[]"
        }, 0);
        created.Slug.Should().Be("mixed-case-page");

        var act = () => service.CreateAsync(new CreateCmsPageRequest
        {
            Slug = "MIXED-case-PAGE",
            Title = "T",
            Content = "[]"
        }, 0);
        Assert.Same(ErrorCode.CMS_PAGE_DUPLICATED, (await Assert.ThrowsAsync<AppException>(act)).ErrorCode);
    }

    [Fact]
    public void CreateValidator_DescriptionBoundaries()
    {
        var validator = new CreateCmsPageRequestValidator();

        validator.Validate(ValidCreateRequest()).IsValid.Should().BeTrue();

        var empty = ValidCreateRequest();
        empty.Description = string.Empty;
        validator.Validate(empty).IsValid.Should().BeTrue();

        var exact = ValidCreateRequest();
        exact.Description = new string('a', 500);
        validator.Validate(exact).IsValid.Should().BeTrue();

        var over = ValidCreateRequest();
        over.Description = new string('a', 501);
        validator.Validate(over).IsValid.Should().BeFalse();
    }

    [Fact]
    public void CreateValidator_BannerPublicIdBoundaries()
    {
        var validator = new CreateCmsPageRequestValidator();

        var ok = ValidCreateRequest();
        ok.BannerImagePublicId = "cms/banner-1";
        validator.Validate(ok).IsValid.Should().BeTrue();

        var over = ValidCreateRequest();
        over.BannerImagePublicId = new string('a', 501);
        validator.Validate(over).IsValid.Should().BeFalse();
    }

    [Fact]
    public async Task Mutations_StoreCurrentUserAndBannerPublicId()
    {
        await using var context = CreateContext();
        var service = CreateService(context);

        var created = await service.CreateAsync(ValidCreateRequest(), 99);
        created.UpdatedBy.Should().Be(99);

        var updated = await service.UpdateAsync(created.Id, new UpdateCmsPageRequest
        {
            Title = "T",
            Content = "[]",
            IsActive = true,
            BannerImagePublicId = "cms/banner-1"
        }, 77);
        updated.UpdatedBy.Should().Be(77);
        updated.BannerImagePublicId.Should().Be("cms/banner-1");
    }

    [Fact]
    public async Task Republish_ResetsPublishedAt_WhileOrdinaryUpdateKeepsIt()
    {
        await using var context = CreateContext();
        var service = CreateService(context);
        var created = await service.CreateAsync(ValidCreateRequest(), 0);

        var archived = await service.UpdateAsync(created.Id, new UpdateCmsPageRequest
        {
            Title = "T",
            Content = "[]",
            IsActive = true,
            Status = "DRAFT"
        }, 0);
        archived.PublishedAt.Should().Be(created.PublishedAt);

        var republished = await service.UpdateAsync(archived.Id, new UpdateCmsPageRequest
        {
            Title = "T",
            Content = "[]",
            IsActive = true,
            Status = "PUBLISHED"
        }, 0);
        republished.PublishedAt.Should().NotBeNull();
        republished.PublishedAt.Should().BeOnOrAfter(archived.PublishedAt!.Value);

        var touched = await service.UpdateAsync(republished.Id, new UpdateCmsPageRequest
        {
            Title = "T2",
            Content = "[]",
            IsActive = true,
            Status = "PUBLISHED"
        }, 0);
        touched.PublishedAt.Should().Be(republished.PublishedAt);
    }

    [Fact]
    public async Task LegacyToggleOn_PublishesDraft()
    {
        await using var context = CreateContext();
        var service = CreateService(context);
        var draft = ValidCreateRequest("draft-legacy");
        draft.Status = "DRAFT";
        var created = await service.CreateAsync(draft, 0);

        var updated = await service.UpdateAsync(created.Id, new UpdateCmsPageRequest
        {
            Title = "T",
            Content = "[]",
            IsActive = true
        }, 0);

        updated.Status.Should().Be("PUBLISHED");
        updated.IsActive.Should().BeTrue();
        (await service.GetBySlugAsync("draft-legacy", lang: null)).Should().NotBeNull();
    }

    [Fact]
    public async Task GetNavigation_FiltersByContentTypeAndCategory()
    {        await using var context = CreateContext();
        var service = CreateService(context);
        await service.CreateAsync(ValidCreateRequest("guide-a"), 0);

        var policy = ValidCreateRequest("policy-a");
        policy.ContentType = "POLICY";
        policy.Category = "REGULATION";
        await service.CreateAsync(policy, 0);

        var guides = await service.GetNavigationAsync("GUIDE", null);
        guides.Select(x => x.Slug).Should().ContainSingle("guide-a");

        var help = await service.GetNavigationAsync(null, "GENERAL");
        help.Select(x => x.Slug).Should().ContainSingle("guide-a");

        var all = await service.GetNavigationAsync();
        all.Select(x => x.Slug).Should().BeEquivalentTo("guide-a", "policy-a");

        var navItem = all.Single(x => x.Slug == "guide-a");
        navItem.ContentType.Should().Be("GUIDE");
        navItem.Category.Should().Be("GENERAL");
    }

    [Fact]
    public async Task GetAll_FiltersByStatusContentTypeCategory()
    {
        await using var context = CreateContext();
        var service = CreateService(context);
        await service.CreateAsync(ValidCreateRequest("guide-a"), 0);

        var draft = ValidCreateRequest("draft-a");
        draft.Status = "DRAFT";
        draft.ContentType = "POLICY";
        draft.Category = "REGULATION";
        await service.CreateAsync(draft, 0);

        (await service.GetAllAsync(null, 1, 10, "DRAFT", null, null))
            .Items.Select(x => x.Slug).Should().ContainSingle("draft-a");
        (await service.GetAllAsync(null, 1, 10, null, "POLICY", null))
            .Items.Select(x => x.Slug).Should().ContainSingle("draft-a");
        (await service.GetAllAsync(null, 1, 10, null, null, "GENERAL"))
            .Items.Select(x => x.Slug).Should().ContainSingle("guide-a");
        (await service.GetAllAsync(null, 1, 10))
            .TotalCount.Should().Be(2);
    }

    [Fact]
    public async Task FaqPages_AreIsolatedFromGuideAndPolicyNavigation()
    {
        await using var context = CreateContext();
        var service = CreateService(context);

        var guide = ValidCreateRequest("guide-iso");
        guide.ContentType = "GUIDE";
        guide.Category = "GENERAL";
        await service.CreateAsync(guide, 0);

        var faq = ValidCreateRequest("faq-iso");
        faq.ContentType = "FAQ";
        faq.Category = "OWNER";
        await service.CreateAsync(faq, 0);

        var guideNav = await service.GetNavigationAsync("GUIDE", null);
        guideNav.Select(x => x.Slug).Should().ContainSingle("guide-iso");

        var faqNav = await service.GetNavigationAsync("FAQ", null);
        faqNav.Select(x => x.Slug).Should().ContainSingle("faq-iso");

        var ownerNav = await service.GetNavigationAsync("FAQ", "OWNER");
        ownerNav.Select(x => x.Slug).Should().ContainSingle("faq-iso");

        var customerNav = await service.GetNavigationAsync("FAQ", "CUSTOMER");
        customerNav.Should().BeEmpty();
    }

    public static TheoryData<string, string?, bool> MatrixCases() => new()
    {
        { "POLICY", "POLICY", false },
        { "POLICY", "REGULATION", true },
        { "POLICY", "HELP", false },
        { "POLICY", "GENERAL", true },
        { "POLICY", "OWNER", false },
        { "POLICY", "CUSTOMER", false },
        { "GUIDE", "POLICY", false },
        { "GUIDE", "REGULATION", false },
        { "GUIDE", "HELP", false },
        { "GUIDE", "GENERAL", true },
        { "GUIDE", "OWNER", true },
        { "GUIDE", "CUSTOMER", true },
        { "FAQ", "POLICY", false },
        { "FAQ", "REGULATION", false },
        { "FAQ", "HELP", false },
        { "FAQ", "GENERAL", true },
        { "FAQ", "OWNER", true },
        { "FAQ", "CUSTOMER", true },
    };

    [Theory]
    [MemberData(nameof(MatrixCases))]
    public void CreateValidator_Matrix(string contentType, string? category, bool expectedValid)
    {
        var request = ValidCreateRequest($"m-{contentType}-{category}".ToLowerInvariant());
        request.ContentType = contentType;
        request.Category = category;
        new CreateCmsPageRequestValidator().Validate(request).IsValid.Should().Be(expectedValid);
    }

    [Theory]
    [MemberData(nameof(MatrixCases))]
    public void UpdateValidator_Matrix(string contentType, string? category, bool expectedValid)
    {
        var request = new UpdateCmsPageRequest
        {
            Title = "T",
            Content = "C",
            ContentType = contentType,
            Category = category
        };
        new UpdateCmsPageRequestValidator().Validate(request).IsValid.Should().Be(expectedValid);
    }

    [Theory]
    [MemberData(nameof(MatrixCases))]
    public async Task Service_Create_Matrix(string contentType, string? category, bool expectedValid)
    {
        await using var context = CreateContext();
        var service = CreateService(context);
        var request = ValidCreateRequest($"svc-{contentType}-{category}".ToLowerInvariant());
        request.ContentType = contentType;
        request.Category = category;

        if (expectedValid)
        {
            var page = await service.CreateAsync(request, 0);
            page.Category.Should().Be(category);
        }
        else
        {
            (await service.Invoking(s => s.CreateAsync(request, 0)).Should().ThrowAsync<AppException>())
                .Which.ErrorCode.Should().Be(ErrorCode.CMS_INVALID_COMBINATION);
        }
    }

    [Fact]
    public async Task Service_Update_RejectsInvalidPair()
    {
        await using var context = CreateContext();
        var service = CreateService(context);
        var created = await service.CreateAsync(ValidCreateRequest("upd-pair"), 0);

        var act = () => service.UpdateAsync(created.Id, new UpdateCmsPageRequest
        {
            Title = created.Title,
            Content = created.Content,
            Category = "POLICY",
            ExpectedVersion = created.Version
        }, 0);

        (await act.Should().ThrowAsync<AppException>())
            .Which.ErrorCode.Should().Be(ErrorCode.CMS_INVALID_COMBINATION);
    }

    [Fact]
    public async Task Service_Update_TitleOnly_KeepsValidPair()
    {
        await using var context = CreateContext();
        var service = CreateService(context);
        var created = await service.CreateAsync(ValidCreateRequest("upd-keep"), 0);

        var updated = await service.UpdateAsync(created.Id, new UpdateCmsPageRequest
        {
            Title = "New title",
            Content = created.Content,
            ExpectedVersion = created.Version
        }, 0);

        updated.Title.Should().Be("New title");
        updated.Category.Should().Be("GENERAL");
    }

    [Fact]
    public async Task Navigation_FaqGeneral_AppearsInBothTabs()
    {
        await using var context = CreateContext();
        var service = CreateService(context);

        foreach (var (slug, category) in new[] { ("f-owner", "OWNER"), ("f-general", "GENERAL"), ("f-customer", "CUSTOMER") })
        {
            var req = ValidCreateRequest(slug);
            req.ContentType = "FAQ";
            req.Category = category;
            await service.CreateAsync(req, 0);
        }

        var ownerNav = await service.GetNavigationAsync("FAQ", "OWNER");
        ownerNav.Select(x => x.Slug).Should().BeEquivalentTo("f-owner", "f-general");

        var customerNav = await service.GetNavigationAsync("FAQ", "CUSTOMER");
        customerNav.Select(x => x.Slug).Should().BeEquivalentTo("f-customer", "f-general");
    }

    [Fact]
    public async Task Navigation_Guide_IncludesAllGuideCategories()
    {
        await using var context = CreateContext();
        var service = CreateService(context);

        foreach (var (slug, category) in new[] { ("g-general", "GENERAL"), ("g-owner", "OWNER"), ("g-customer", "CUSTOMER") })
        {
            var req = ValidCreateRequest(slug);
            req.ContentType = "GUIDE";
            req.Category = category;
            await service.CreateAsync(req, 0);
        }

        var nav = await service.GetNavigationAsync("GUIDE", null);
        nav.Select(x => x.Slug).Should().BeEquivalentTo("g-general", "g-owner", "g-customer");
    }

    [Fact]
    public async Task Navigation_Policy_OnlyGeneralAndRegulation()
    {
        await using var context = CreateContext();
        var service = CreateService(context);

        foreach (var (slug, category) in new[] { ("p-general", "GENERAL"), ("p-regulation", "REGULATION") })
        {
            var req = ValidCreateRequest(slug);
            req.ContentType = "POLICY";
            req.Category = category;
            await service.CreateAsync(req, 0);
        }

        var nav = await service.GetNavigationAsync("POLICY", null);
        nav.Select(x => x.Slug).Should().BeEquivalentTo("p-general", "p-regulation");
    }
}
