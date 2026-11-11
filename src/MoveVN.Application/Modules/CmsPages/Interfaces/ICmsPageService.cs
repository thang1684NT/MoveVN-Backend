using MoveVN.Application.Common.Models;
using MoveVN.Application.Modules.CmsPages.DTOs;

namespace MoveVN.Application.Modules.CmsPages.Interfaces;

public interface ICmsPageService
{
    Task<List<CmsPageNavigationItem>> GetNavigationAsync(string? contentType = null, string? category = null, string? lang = null, CancellationToken cancellationToken = default);
    Task<PagedResult<CmsPageResponse>> GetAllAsync(string? keyword, int page, int pageSize, string? status = null, string? contentType = null, string? category = null, CancellationToken cancellationToken = default);
    Task<CmsPageResponse> GetByIdAsync(int id, CancellationToken cancellationToken = default);
    Task<CmsPageResponse?> GetBySlugAsync(string slug, string? lang = null, CancellationToken cancellationToken = default);
    Task<CmsPageResponse> CreateAsync(CreateCmsPageRequest request, long userId, CancellationToken cancellationToken = default);
    Task<CmsPageResponse> UpdateAsync(int id, UpdateCmsPageRequest request, long userId, CancellationToken cancellationToken = default);
    Task DeleteAsync(int id, CancellationToken cancellationToken = default);
    Task<SaveCmsPageResult> SaveWithImagesAsync(SaveCmsPageRequest request, long userId, CancellationToken cancellationToken = default);
    Task<List<CmsPageTranslationResponse>> GetTranslationsAsync(int pageId, CancellationToken cancellationToken = default);
    Task<CmsPageTranslationResponse?> GetTranslationAsync(int pageId, string locale, CancellationToken cancellationToken = default);
    Task<CmsPageTranslationResponse> SaveTranslationAsync(int pageId, string locale, SaveCmsPageTranslationRequest request, long userId, CancellationToken cancellationToken = default);
    Task DeleteTranslationAsync(int pageId, string locale, CancellationToken cancellationToken = default);
}
