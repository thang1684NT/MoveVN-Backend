using Microsoft.AspNetCore.Mvc;
using MoveVN.Application.Common.Models;
using MoveVN.Application.Modules.CmsPages.DTOs;
using MoveVN.Application.Modules.CmsPages.Interfaces;

namespace MoveVN.Api.Controllers;

[Route("api/cms-pages")]
public class CmsPagesController : BaseApiController
{
    private readonly ICmsPageService _service;

    public CmsPagesController(ICmsPageService service)
    {
        _service = service;
    }

    [HttpGet("navigation")]
    public async Task<ActionResult<ApiResponse<List<CmsPageNavigationItem>>>> GetNavigation(
        [FromQuery] string? contentType,
        [FromQuery] string? category,
        [FromQuery] string? lang,
        CancellationToken cancellationToken = default)
    {
        var effectiveLang = MoveVN.Api.Extensions.LangResolver.Resolve(Request, lang);
        return Success(await _service.GetNavigationAsync(contentType, category, effectiveLang, cancellationToken));
    }

    [HttpGet("{slug}")]
    public async Task<ActionResult<ApiResponse<CmsPageResponse?>>> GetBySlug(
        string slug,
        [FromQuery] string? lang,
        CancellationToken cancellationToken = default)
    {
        var effectiveLang = MoveVN.Api.Extensions.LangResolver.Resolve(Request, lang);
        return Success(await _service.GetBySlugAsync(slug, effectiveLang, cancellationToken));
    }
}
