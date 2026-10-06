using FluentValidation;
using MoveVN.Application.Modules.CmsPages.DTOs;
using MoveVN.Domain.Entities;

namespace MoveVN.Application.Modules.CmsPages.Validators;

public class CreateCmsPageRequestValidator : AbstractValidator<CreateCmsPageRequest>
{
    public CreateCmsPageRequestValidator()
    {
        RuleFor(x => x)
            .Must(x => Services.CmsCategoryMatrix.IsValidCombination(x.ContentType, x.Category))
            .WithMessage("Category khong hop le voi ContentType. POLICY chi di voi REGULATION/GENERAL; GUIDE di voi GENERAL/OWNER/CUSTOMER; FAQ di voi GENERAL/OWNER/CUSTOMER.")
            .When(x => x.Category is not null);
        RuleFor(x => x.Slug).NotEmpty().MaximumLength(100).Matches("^[a-z0-9-]+$");
        RuleFor(x => x.Title).NotEmpty().MaximumLength(200);
        RuleFor(x => x.Content).NotEmpty();
        RuleFor(x => x.ContentType)
            .MaximumLength(20)
            .Must(BeValidContentType)
            .WithMessage("ContentType kh\u00F4ng h\u1EE3p l\u1EC7. Ch\u1EC9 ch\u1EA5p nh\u1EADn POLICY/GUIDE/FAQ.")
            .When(x => x.ContentType is not null);
        RuleFor(x => x.Category)
            .MaximumLength(50)
            .Must(BeValidCategory)
            .WithMessage("Category kh\u00F4ng h\u1EE3p l\u1EC7. Ch\u1EC9 ch\u1EA5p nh\u1EADn POLICY/REGULATION/HELP/GENERAL/OWNER/CUSTOMER.")
            .When(x => x.Category is not null);
        RuleFor(x => x.Description)
            .MaximumLength(500)
            .When(x => x.Description is not null);
        RuleFor(x => x.BannerImageUrl)
            .MaximumLength(2000)
            .Must(BeValidImageUrl)
            .WithMessage("BannerImageUrl ph\u1EA3i l\u00E0 URL http(s) h\u1EE3p l\u1EC7.")
            .When(x => x.BannerImageUrl is not null);
        RuleFor(x => x.BannerImagePublicId)
            .MaximumLength(500)
            .When(x => x.BannerImagePublicId is not null);
        RuleFor(x => x.DisplayOrder!.Value)
            .GreaterThanOrEqualTo(0)
            .When(x => x.DisplayOrder.HasValue);
        RuleFor(x => x.Status)
            .MaximumLength(20)
            .Must(BeValidStatus)
            .WithMessage("Status kh\u00F4ng h\u1EE3p l\u1EC7. Ch\u1EC9 ch\u1EA5p nh\u1EADn DRAFT/PUBLISHED.")
            .When(x => x.Status is not null);
    }

    private static bool BeValidContentType(string? value)
        => value is not null
            && (value.Equals(CmsPageContentType.Policy, StringComparison.OrdinalIgnoreCase)
                || value.Equals(CmsPageContentType.Guide, StringComparison.OrdinalIgnoreCase)
                || value.Equals(CmsPageContentType.Faq, StringComparison.OrdinalIgnoreCase));

    private static bool BeValidCategory(string? value)
        => value is not null
            && (value.Equals(CmsPageCategory.Policy, StringComparison.OrdinalIgnoreCase)
                || value.Equals(CmsPageCategory.Regulation, StringComparison.OrdinalIgnoreCase)
                || value.Equals(CmsPageCategory.Help, StringComparison.OrdinalIgnoreCase)
                || value.Equals(CmsPageCategory.General, StringComparison.OrdinalIgnoreCase)
                || value.Equals(CmsPageCategory.Owner, StringComparison.OrdinalIgnoreCase)
                || value.Equals(CmsPageCategory.Customer, StringComparison.OrdinalIgnoreCase));

    private static bool BeValidStatus(string? value)
        => value is not null
            && (value.Equals(CmsPageStatus.Draft, StringComparison.OrdinalIgnoreCase)
                || value.Equals(CmsPageStatus.Published, StringComparison.OrdinalIgnoreCase));

    private static bool BeValidImageUrl(string? url)
        => Uri.TryCreate(url, UriKind.Absolute, out var uri)
            && (uri.Scheme == Uri.UriSchemeHttp || uri.Scheme == Uri.UriSchemeHttps);
}

public class UpdateCmsPageRequestValidator : AbstractValidator<UpdateCmsPageRequest>
{
    public UpdateCmsPageRequestValidator()
    {
        RuleFor(x => x)
            .Must(x => Services.CmsCategoryMatrix.IsValidCombination(x.ContentType, x.Category))
            .WithMessage("Category khong hop le voi ContentType. POLICY chi di voi REGULATION/GENERAL; GUIDE di voi GENERAL/OWNER/CUSTOMER; FAQ di voi GENERAL/OWNER/CUSTOMER.")
            .When(x => x.Category is not null && x.ContentType is not null);
        RuleFor(x => x.Title).NotEmpty().MaximumLength(200);
        RuleFor(x => x.Content).NotEmpty();
        RuleFor(x => x.ContentType)
            .MaximumLength(20)
            .Must(BeValidContentType)
            .WithMessage("ContentType kh\u00F4ng h\u1EE3p l\u1EC7. Ch\u1EC9 ch\u1EA5p nh\u1EADn POLICY/GUIDE/FAQ.")
            .When(x => x.ContentType is not null);
        RuleFor(x => x.Category)
            .MaximumLength(50)
            .Must(BeValidCategory)
            .WithMessage("Category kh\u00F4ng h\u1EE3p l\u1EC7. Ch\u1EC9 ch\u1EA5p nh\u1EADn POLICY/REGULATION/HELP/GENERAL/OWNER/CUSTOMER.")
            .When(x => x.Category is not null);
        RuleFor(x => x.Description)
            .MaximumLength(500)
            .When(x => x.Description is not null);
        RuleFor(x => x.BannerImageUrl)
            .MaximumLength(2000)
            .Must(BeValidImageUrl)
            .WithMessage("BannerImageUrl ph\u1EA3i l\u00E0 URL http(s) h\u1EE3p l\u1EC7.")
            .When(x => x.BannerImageUrl is not null);
        RuleFor(x => x.BannerImagePublicId)
            .MaximumLength(500)
            .When(x => x.BannerImagePublicId is not null);
        RuleFor(x => x.DisplayOrder!.Value)
            .GreaterThanOrEqualTo(0)
            .When(x => x.DisplayOrder.HasValue);
        RuleFor(x => x.Status)
            .MaximumLength(20)
            .Must(BeValidStatus)
            .WithMessage("Status kh\u00F4ng h\u1EE3p l\u1EC7. Ch\u1EC9 ch\u1EA5p nh\u1EADn DRAFT/PUBLISHED.")
            .When(x => x.Status is not null);
    }

    private static bool BeValidContentType(string? value)
        => value is not null
            && (value.Equals(CmsPageContentType.Policy, StringComparison.OrdinalIgnoreCase)
                || value.Equals(CmsPageContentType.Guide, StringComparison.OrdinalIgnoreCase)
                || value.Equals(CmsPageContentType.Faq, StringComparison.OrdinalIgnoreCase));

    private static bool BeValidCategory(string? value)
        => value is not null
            && (value.Equals(CmsPageCategory.Policy, StringComparison.OrdinalIgnoreCase)
                || value.Equals(CmsPageCategory.Regulation, StringComparison.OrdinalIgnoreCase)
                || value.Equals(CmsPageCategory.Help, StringComparison.OrdinalIgnoreCase)
                || value.Equals(CmsPageCategory.General, StringComparison.OrdinalIgnoreCase)
                || value.Equals(CmsPageCategory.Owner, StringComparison.OrdinalIgnoreCase)
                || value.Equals(CmsPageCategory.Customer, StringComparison.OrdinalIgnoreCase));

    private static bool BeValidStatus(string? value)
        => value is not null
            && (value.Equals(CmsPageStatus.Draft, StringComparison.OrdinalIgnoreCase)
                || value.Equals(CmsPageStatus.Published, StringComparison.OrdinalIgnoreCase));

    private static bool BeValidImageUrl(string? url)
        => Uri.TryCreate(url, UriKind.Absolute, out var uri)
            && (uri.Scheme == Uri.UriSchemeHttp || uri.Scheme == Uri.UriSchemeHttps);
}

public class SaveCmsPageRequestValidator : AbstractValidator<SaveCmsPageRequest>
{
    public SaveCmsPageRequestValidator()
    {
        RuleFor(x => x)
            .Must(x => Services.CmsCategoryMatrix.IsValidCombination(x.ContentType, x.Category))
            .WithMessage("Category khong hop le voi ContentType. POLICY chi di voi REGULATION/GENERAL; GUIDE di voi GENERAL/OWNER/CUSTOMER; FAQ di voi GENERAL/OWNER/CUSTOMER.")
            .When(x => x.Category is not null);
        RuleFor(x => x.Id)
            .GreaterThan(0)
            .When(x => x.Id.HasValue);
        RuleFor(x => x.Slug!)
            .NotEmpty()
            .MaximumLength(100)
            .Matches("^[a-z0-9-]+$")
            .When(x => !x.Id.HasValue);
        RuleFor(x => x.Title).NotEmpty().MaximumLength(200);
        RuleFor(x => x.Content).NotEmpty();
        RuleFor(x => x.ContentType)
            .MaximumLength(20)
            .Must(BeValidContentType)
            .WithMessage("ContentType khÃ´ng há»£p lá»‡. Chá»‰ cháº¥p nháº­n POLICY/GUIDE/FAQ.")
            .When(x => x.ContentType is not null);
        RuleFor(x => x.Category)
            .MaximumLength(50)
            .Must(BeValidCategory)
            .WithMessage("Category khÃ´ng há»£p lá»‡. Chá»‰ cháº¥p nháº­n POLICY/REGULATION/HELP/GENERAL/OWNER/CUSTOMER.")
            .When(x => x.Category is not null);
        RuleFor(x => x.Description)
            .MaximumLength(500)
            .When(x => x.Description is not null);
        RuleFor(x => x.DisplayOrder!.Value)
            .GreaterThanOrEqualTo(0)
            .When(x => x.DisplayOrder.HasValue);
        RuleFor(x => x.Status)
            .MaximumLength(20)
            .Must(BeValidStatus)
            .WithMessage("Status khÃ´ng há»£p lá»‡. Chá»‰ cháº¥p nháº­n DRAFT/PUBLISHED.")
            .When(x => x.Status is not null);
        RuleFor(x => x.BannerMode)
            .Must(BeValidBannerMode)
            .WithMessage("Cháº¿ Ä‘á»™ banner khÃ´ng há»£p lá»‡. Chá»‰ cháº¥p nháº­n keep/remove/upload.");
        RuleFor(x => x.BannerFile)
            .NotNull()
            .WithMessage("Cháº¿ Ä‘á»™ upload banner nhÆ°ng thiáº¿u file áº£nh.")
            .When(x => x.BannerMode is not null
                && x.BannerMode.Equals(CmsBannerSaveMode.Upload, StringComparison.OrdinalIgnoreCase));
    }

    private static bool BeValidContentType(string? value)
        => value is not null
            && (value.Equals(CmsPageContentType.Policy, StringComparison.OrdinalIgnoreCase)
                || value.Equals(CmsPageContentType.Guide, StringComparison.OrdinalIgnoreCase)
                || value.Equals(CmsPageContentType.Faq, StringComparison.OrdinalIgnoreCase));

    private static bool BeValidCategory(string? value)
        => value is not null
            && (value.Equals(CmsPageCategory.Policy, StringComparison.OrdinalIgnoreCase)
                || value.Equals(CmsPageCategory.Regulation, StringComparison.OrdinalIgnoreCase)
                || value.Equals(CmsPageCategory.Help, StringComparison.OrdinalIgnoreCase)
                || value.Equals(CmsPageCategory.General, StringComparison.OrdinalIgnoreCase)
                || value.Equals(CmsPageCategory.Owner, StringComparison.OrdinalIgnoreCase)
                || value.Equals(CmsPageCategory.Customer, StringComparison.OrdinalIgnoreCase));

    private static bool BeValidStatus(string? value)
        => value is not null
            && (value.Equals(CmsPageStatus.Draft, StringComparison.OrdinalIgnoreCase)
                || value.Equals(CmsPageStatus.Published, StringComparison.OrdinalIgnoreCase));

    private static bool BeValidBannerMode(string? value)
        => value is not null
            && (value.Equals(CmsBannerSaveMode.Keep, StringComparison.OrdinalIgnoreCase)
                || value.Equals(CmsBannerSaveMode.Remove, StringComparison.OrdinalIgnoreCase)
                || value.Equals(CmsBannerSaveMode.Upload, StringComparison.OrdinalIgnoreCase));
}

