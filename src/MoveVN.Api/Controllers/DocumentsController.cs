using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using MoveVN.Application.Modules.Documents.Interfaces;

namespace MoveVN.Api.Controllers;

/// <summary>
/// Serves CCCD / GPLX / cavet images as authenticated bytes. Responses deliberately never
/// contain the provider URL, a redirect, or a public reference.
/// </summary>
[Authorize]
[Microsoft.AspNetCore.RateLimiting.EnableRateLimiting("DocumentRead")]
[Route("api/documents")]
public class DocumentsController : BaseApiController
{
    private readonly IDocumentAccessService _documentAccessService;

    public DocumentsController(IDocumentAccessService documentAccessService)
    {
        _documentAccessService = documentAccessService;
    }

    [HttpGet("verifications/{requestId:long}/{side}")]
    public async Task<IActionResult> GetVerificationImage(
        long requestId, string side, CancellationToken cancellationToken = default)
    {
        var image = await _documentAccessService.GetVerificationImageAsync(requestId, side, cancellationToken);
        return DocumentFile(image);
    }

    [HttpGet("vehicles/{documentId:long}")]
    public async Task<IActionResult> GetVehicleDocumentImage(
        long documentId, CancellationToken cancellationToken = default)
    {
        var image = await _documentAccessService.GetVehicleDocumentImageAsync(documentId, cancellationToken);
        return DocumentFile(image);
    }

    private IActionResult DocumentFile(DocumentImageContent image)
    {
        Response.Headers.CacheControl = "private, no-store";
        Response.Headers["X-Content-Type-Options"] = "nosniff";
        Response.Headers["Content-Disposition"] = "inline";
        return File(image.Content, image.ContentType);
    }
}
