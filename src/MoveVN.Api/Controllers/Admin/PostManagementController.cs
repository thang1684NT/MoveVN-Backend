using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using MoveVN.Application.Common.Models;
using MoveVN.Application.Modules.Admin.DTOs;
using MoveVN.Application.Modules.Admin.Interfaces;
using MoveVN.Application.Modules.Auth.Interfaces;
using MoveVN.Application.Modules.Vehicles.DTOs;

namespace MoveVN.Api.Controllers.Admin;

[Authorize(Roles = "Admin")]
[Route("api/admin/posts")]
public class PostManagementController : BaseApiController
{
    private readonly IAdminPostManagementService _postManagementService;
    private readonly ICurrentUserContext _currentUser;

    public PostManagementController(IAdminPostManagementService postManagementService, ICurrentUserContext currentUser)
    {
        _postManagementService = postManagementService;
        _currentUser = currentUser;
    }

    [HttpPost("documents")]
    [RequestSizeLimit(11 * 1024 * 1024)]
    public async Task<ActionResult<ApiResponse<object>>> UploadDocument(
        IFormFile file,
        [FromServices] MoveVN.Application.Modules.Documents.Interfaces.IDocumentUploadTicketService tickets,
        CancellationToken cancellationToken)
    {
        if (file is null || file.Length is <= 0 or > 10 * 1024 * 1024
            || !new[] { ".jpg", ".jpeg", ".png", ".webp" }.Contains(Path.GetExtension(file.FileName).ToLowerInvariant()))
            return BadRequest(ApiResponse<object>.Failed("VALIDATION_ERROR", "Document must be a JPG, PNG or WebP image under 10MB."));
        await using var stream = file.OpenReadStream();
        var ticket = await tickets.UploadAsync(stream, file.FileName, cancellationToken);
        Response.Headers.CacheControl = "private, no-store";
        return Success<object>(new { ticket });
    }

    [HttpGet("stats")]
    public async Task<ActionResult<ApiResponse<AdminPostStatsResponse>>> GetStats([FromQuery] int days = 30,
        [FromQuery] string? vehicleType = null, CancellationToken cancellationToken = default)
    {
        var result = await _postManagementService.GetPostStatsAsync(cancellationToken, days, vehicleType);
        return Success(result);
    }

    [HttpPost("ocr-preview")]
    public async Task<ActionResult<ApiResponse<AdminVehicleOcrPreviewResponse>>> PreviewOcr(
        [FromForm] AdminVehicleOcrPreviewForm request,
        CancellationToken cancellationToken)
    {
        var result = await _postManagementService.PreviewVehicleOcrAsync(new AdminVehicleOcrPreviewRequest
        {
            CavetImage = request.CavetImage is null
                ? null
                : await ToDocumentAsync(request.CavetImage, cancellationToken),
            ExpectedLicensePlate = request.ExpectedLicensePlate,
            ExpectedBrand = request.ExpectedBrand,
            ExpectedModel = request.ExpectedModel,
            VehicleType = request.VehicleType
        }, cancellationToken);
        return Success(result);
    }

    [HttpPost("vehicles")]
    public async Task<ActionResult<ApiResponse<VehicleDetailResponse>>> CreateVehicle(
        [FromBody] CreateAdminVehicleRequest request,
        CancellationToken cancellationToken)
    {
        var adminUserId = _currentUser.UserId!.Value;
        var result = await _postManagementService.CreateVehicleAsync(request, adminUserId, cancellationToken);
        return Success(result, "Vehicle created successfully.");
    }

    [HttpGet("owners")]
    public async Task<ActionResult<ApiResponse<PagedResult<AdminOwnerListItem>>>> GetOwners(
        [FromQuery] string? keyword,
        [FromQuery] int page = 1,
        [FromQuery] int pageSize = 10,
        CancellationToken cancellationToken = default)
    {
        var result = await _postManagementService.GetOwnersWithVehiclesAsync(keyword, page, pageSize, cancellationToken);
        return Success(result);
    }

    [HttpGet("owners/{ownerId}/vehicles")]
    public async Task<ActionResult<ApiResponse<PagedResult<AdminOwnerVehicleListItem>>>> GetOwnerVehicles(
        long ownerId,
        [FromQuery] string? vehicleType,
        [FromQuery] int page = 1,
        [FromQuery] int pageSize = 10,
        CancellationToken cancellationToken = default)
    {
        var result = await _postManagementService.GetOwnerVehiclesAsync(ownerId, vehicleType, page, pageSize, cancellationToken);
        return Success(result);
    }

    [HttpGet("vehicles/{vehicleId}")]
    public async Task<ActionResult<ApiResponse<VehicleDetailResponse>>> GetVehicleById(
        long vehicleId,
        CancellationToken cancellationToken = default)
    {
        var result = await _postManagementService.GetVehicleByIdAsync(vehicleId, cancellationToken);
        return Success(result);
    }

    [HttpPut("vehicles/{vehicleId}")]
    public async Task<ActionResult<ApiResponse<VehicleDetailResponse>>> UpdateVehicle(
        long vehicleId,
        [FromBody] UpdateAdminVehicleRequest request,
        CancellationToken cancellationToken)
    {
        var result = await _postManagementService.UpdateVehicleAsync(vehicleId, request, cancellationToken);
        return Success(result, "Vehicle updated successfully.");
    }

    private static async Task<AdminDocumentFile> ToDocumentAsync(IFormFile file, CancellationToken cancellationToken)
    {
        await using var stream = file.OpenReadStream();
        using var memory = new MemoryStream();
        await stream.CopyToAsync(memory, cancellationToken);
        return new AdminDocumentFile { FileName = file.FileName, Content = memory.ToArray() };
    }
}

public sealed class AdminVehicleOcrPreviewForm
{
    public IFormFile? CavetImage { get; set; }
    public string? ExpectedLicensePlate { get; set; }
    public string? ExpectedBrand { get; set; }
    public string? ExpectedModel { get; set; }
    public string VehicleType { get; set; } = string.Empty;
}
