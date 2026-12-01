using FluentValidation;
using Hangfire;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using MoveVN.Application.Common.Models;
using AppValidationException = MoveVN.Application.Common.Exceptions.ValidationException;
using MoveVN.Application.Modules.Auth.Interfaces;
using MoveVN.Application.Modules.CmsPages.DTOs;
using MoveVN.Application.Modules.CmsPages.Interfaces;
using MoveVN.Api.Services;

namespace MoveVN.Api.Controllers.Admin;

[Authorize(Roles = "Admin")]
[Route("api/admin/cms-pages")]
public class CmsPagesController : BaseApiController
{
    // 100 images x 5MB + multipart overhead.
    private const long MaxSaveBodyBytes = 550L * 1024 * 1024;

    private readonly ICmsPageService _service;
    private readonly ICurrentUserContext _currentUser;
    private readonly IValidator<SaveCmsPageRequest> _saveValidator;
    private readonly IBackgroundJobClient _backgroundJobs;

    public CmsPagesController(
        ICmsPageService service,
        ICurrentUserContext currentUser,
        IValidator<SaveCmsPageRequest> saveValidator,
        IBackgroundJobClient backgroundJobs)
    {
        _service = service;
        _currentUser = currentUser;
        _saveValidator = saveValidator;
        _backgroundJobs = backgroundJobs;
    }

    [HttpGet]
    public async Task<ActionResult<ApiResponse<PagedResult<CmsPageResponse>>>> GetAll(
        [FromQuery] string? keyword,
        [FromQuery] int page = 1,
        [FromQuery] int pageSize = 10,
        [FromQuery] string? status = null,
        [FromQuery] string? contentType = null,
        [FromQuery] string? category = null,
        CancellationToken cancellationToken = default)
        => Success(await _service.GetAllAsync(keyword, page, pageSize, status, contentType, category, cancellationToken));

    [HttpGet("{id}")]
    public async Task<ActionResult<ApiResponse<CmsPageResponse>>> GetById(int id, CancellationToken cancellationToken = default)
        => Success(await _service.GetByIdAsync(id, cancellationToken));

    [HttpPost]
    public async Task<ActionResult<ApiResponse<CmsPageResponse>>> Create(CreateCmsPageRequest request, CancellationToken cancellationToken = default)
        => Success(await _service.CreateAsync(request, _currentUser.UserId ?? 0, cancellationToken));

    [HttpPut("{id}")]
    public async Task<ActionResult<ApiResponse<CmsPageResponse>>> Update(int id, UpdateCmsPageRequest request, CancellationToken cancellationToken = default)
        => Success(await _service.UpdateAsync(id, request, _currentUser.UserId ?? 0, cancellationToken));

    [HttpDelete("{id}")]
    public async Task<ActionResult<ApiResponse<object>>> Delete(int id, CancellationToken cancellationToken = default)
    {
        await _service.DeleteAsync(id, cancellationToken);
        return Success(new object());
    }

    [HttpPost("{id:int}/embedding")]
    public async Task<ActionResult<ApiResponse<object>>> IndexEmbedding(int id, CancellationToken cancellationToken = default)
    {
        var page = await _service.GetByIdAsync(id, cancellationToken);
        if (!page.IsActive || page.Status != "PUBLISHED")
            return BadRequest(ApiResponse<object>.Failed("CMS_EMBEDDING_NOT_ELIGIBLE", "Chỉ có thể index trang CMS đã xuất bản và đang kích hoạt."));

        _backgroundJobs.Enqueue<AssistantIndexJob>(job => job.IndexPolicyPageAsync(id, CancellationToken.None));
        return Accepted(ApiResponse<object>.Succeeded(new { pageId = id, queued = true }, "Đã đưa trang CMS vào hàng đợi index embedding."));
    }

    /// <summary>
    /// Single multipart CMS save with pending images (create when "id" is absent, update otherwise).
    /// Images are uploaded to Cloudinary only during this call — selecting files in the editor
    /// performs zero uploads. Content file parts must be named "image_{clientId}";
    /// the banner part (if any) must be named "banner".
    /// </summary>
    [HttpPost("save")]
    [RequestSizeLimit(MaxSaveBodyBytes)]
    [RequestFormLimits(MultipartBodyLengthLimit = MaxSaveBodyBytes)]
    public async Task<ActionResult<ApiResponse<SaveCmsPageResult>>> Save(CancellationToken cancellationToken = default)
    {
        var form = await Request.ReadFormAsync(cancellationToken);
        var request = new SaveCmsPageRequest
        {
            Id = ParseOptionalInt(form, "id", "Id phải là số nguyên."),
            Slug = GetField(form, "slug"),
            Title = GetField(form, "title") ?? string.Empty,
            Content = GetField(form, "content") ?? string.Empty,
            ContentType = GetField(form, "contentType"),
            Category = GetField(form, "category"),
            Description = GetField(form, "description"),
            DisplayOrder = ParseOptionalInt(form, "displayOrder", "DisplayOrder phải là số nguyên."),
            Status = GetField(form, "status"),
            IsActive = ParseOptionalBool(form, "isActive") ?? true,
            ExpectedVersion = ParseOptionalInt(form, "expectedVersion", "ExpectedVersion phải là số nguyên."),
            PolicyKey = GetField(form, "policyKey"),
            PolicyScope = GetField(form, "policyScope"),
            EffectiveFromUtc = ParseOptionalUtc(form, "effectiveFromUtc"),
            EffectiveToUtc = ParseOptionalUtc(form, "effectiveToUtc"),
            SupersedesPageId = ParseOptionalInt(form, "supersedesPageId", "SupersedesPageId phải là số nguyên."),
            UpdatePolicyMetadata = ParseOptionalBool(form, "updatePolicyMetadata") ?? false,
            BannerMode = GetField(form, "bannerMode") ?? CmsBannerSaveMode.Keep
        };

        var unknownParts = new List<string>();
        foreach (var file in form.Files)
        {
            if (file.Name == "banner")
            {
                if (request.BannerFile is not null)
                    throw new AppValidationException(["Chỉ được gửi một file banner."]);
                request.BannerFile = ToPendingImage(clientId: string.Empty, file);
            }
            else if (file.Name.StartsWith("image_", StringComparison.Ordinal))
            {
                var clientId = file.Name["image_".Length..];
                if (string.IsNullOrWhiteSpace(clientId))
                    unknownParts.Add(file.Name);
                else
                    request.ContentFiles.Add(ToPendingImage(clientId, file));
            }
            else
            {
                unknownParts.Add(file.Name);
            }
        }
        if (unknownParts.Count > 0)
            throw new AppValidationException([$"File part không hợp lệ: {string.Join(", ", unknownParts.Distinct())}."]);

        var validation = await _saveValidator.ValidateAsync(request, cancellationToken);
        if (!validation.IsValid)
            throw new AppValidationException(validation.Errors.Select(e => e.ErrorMessage).Distinct().ToList());

        return Success(await _service.SaveWithImagesAsync(request, _currentUser.UserId ?? 0, cancellationToken));
    }

    private static string? GetField(IFormCollection form, string key)
    {
        if (!form.TryGetValue(key, out var values))
            return null;
        var value = values.ToString();
        return string.IsNullOrWhiteSpace(value) ? null : value;
    }

    private static int? ParseOptionalInt(IFormCollection form, string key, string error)
    {
        var raw = GetField(form, key);
        if (raw is null)
            return null;
        if (!int.TryParse(raw, out var value))
            throw new AppValidationException([error]);
        return value;
    }

    [HttpGet("{id}/translations")]
    public async Task<ActionResult<ApiResponse<List<CmsPageTranslationResponse>>>> GetTranslations(int id, CancellationToken cancellationToken = default)
        => Success(await _service.GetTranslationsAsync(id, cancellationToken));

    [HttpGet("{id}/translations/{locale}")]
    public async Task<ActionResult<ApiResponse<CmsPageTranslationResponse?>>> GetTranslation(int id, string locale, CancellationToken cancellationToken = default)
        => Success(await _service.GetTranslationAsync(id, locale, cancellationToken));

    [HttpPut("{id}/translations/{locale}")]
    public async Task<ActionResult<ApiResponse<CmsPageTranslationResponse>>> SaveTranslation(
        int id,
        string locale,
        [FromBody] SaveCmsPageTranslationRequest request,
        CancellationToken cancellationToken = default)
        => Success(await _service.SaveTranslationAsync(id, locale, request, _currentUser.UserId ?? 0, cancellationToken));

    [HttpDelete("{id}/translations/{locale}")]
    public async Task<ActionResult<ApiResponse<object>>> DeleteTranslation(int id, string locale, CancellationToken cancellationToken = default)
    {
        await _service.DeleteTranslationAsync(id, locale, cancellationToken);
        return Success(new object());
    }

    private static bool? ParseOptionalBool(IFormCollection form, string key)
    {
        var raw = GetField(form, key);
        if (raw is null)
            return null;
        if (bool.TryParse(raw, out var value))
            return value;
        if (raw == "1")
            return true;
        if (raw == "0")
            return false;
        throw new AppValidationException([$"{key} phải là true/false."]);
    }

    private static DateTime? ParseOptionalUtc(IFormCollection form, string key)
    {
        var raw = GetField(form, key);
        if (raw == null) return null;
        if (!System.Text.RegularExpressions.Regex.IsMatch(raw, @"(?:Z|[+-]\d{2}:\d{2})$", System.Text.RegularExpressions.RegexOptions.IgnoreCase)
            || !DateTimeOffset.TryParse(raw, System.Globalization.CultureInfo.InvariantCulture,
                System.Globalization.DateTimeStyles.None, out var instant))
            throw new AppValidationException([$"{key} phải là thời điểm ISO8601 hợp lệ."]);
        return instant.UtcDateTime;
    }

    private static CmsPendingImageFile ToPendingImage(string clientId, IFormFile file)
        => new()
        {
            ClientId = clientId,
            FileName = file.FileName,
            ContentType = file.ContentType,
            Length = file.Length,
            Content = file.OpenReadStream()
        };
}
