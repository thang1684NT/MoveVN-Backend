using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.DataProtection;
using System.Security.Cryptography;
using System.Text.Json;
using Microsoft.AspNetCore.Mvc;
using MoveVN.Application.Common.Interfaces;
using MoveVN.Application.Common.Models;
using MoveVN.Application.Modules.Auth.Interfaces;
using MoveVN.Application.Modules.Disputes.DTOs;
using MoveVN.Application.Modules.Disputes.Interfaces;

namespace MoveVN.Api.Controllers;

[Authorize]
[Route("api/disputes")]
public class DisputesController : BaseApiController
{
    private readonly IDisputeService _disputeService;
    private readonly ICurrentUserContext _currentUser;
    private readonly ICloudinaryService _cloudinaryService;
    private readonly IDataProtector _evidenceProtector;
    private readonly MoveVN.Application.Modules.Disputes.Services.TrafficFineService _trafficFines;

    public DisputesController(
        IDisputeService disputeService,
        ICurrentUserContext currentUser,
        ICloudinaryService cloudinaryService,
        IDataProtectionProvider dataProtectionProvider,
        MoveVN.Application.Modules.Disputes.Services.TrafficFineService trafficFines)
    {
        _disputeService = disputeService;
        _trafficFines = trafficFines;
        _currentUser = currentUser;
        _cloudinaryService = cloudinaryService;
        _evidenceProtector = dataProtectionProvider.CreateProtector("MoveVN.DisputeEvidence.v1");
    }

    [Authorize(Roles = "Customer,Owner")]
    [HttpPost("evidence-images")]
    [RequestSizeLimit(32 * 1024 * 1024)]
    public async Task<ActionResult<ApiResponse<object>>> UploadEvidenceImages(
        [FromForm] List<IFormFile> images,
        CancellationToken cancellationToken)
    {
        var validationError = ValidateEvidenceImages(images);
        if (validationError is not null)
        {
            return BadRequest(ApiResponse<object>.Failed("DISPUTE_9001", validationError));
        }

        var folder = $"movevn/disputes/{CurrentUserId()}/evidence";
        var urls = new List<string>(images.Count);
        var tokens = new List<string>(images.Count);
        foreach (var image in images)
        {
            await using var stream = image.OpenReadStream();
            var header = new byte[12];
            var read = await stream.ReadAsync(header, cancellationToken);
            if (!IsSupportedImage(header, read))
                return BadRequest(ApiResponse<object>.Failed("DISPUTE_9001", "Chỉ hỗ trợ nội dung ảnh JPG, PNG hoặc WebP."));
            stream.Position = 0;
            var result = await _cloudinaryService.UploadAsync(stream, image.FileName, folder, cancellationToken);
            urls.Add(result.Url);
            tokens.Add(_evidenceProtector.Protect(JsonSerializer.Serialize(new EvidenceReceipt(CurrentUserId(), result.Url, DateTime.UtcNow.AddDays(1)))));
        }

        return Success<object>(new { urls, tokens }, "Evidence images uploaded.");
    }

    [Authorize(Roles = "Customer,Owner")]
    [HttpPost]
    public async Task<ActionResult<ApiResponse<DisputeDetailResponse>>> Create(
        CreateDisputeRequest request,
        CancellationToken cancellationToken)
    {
        ValidateUploadedEvidence(request.EvidenceUrls, request.EvidenceUploadTokens);
        if (request.TrafficFine is not null)
            ValidateUploadedEvidence(request.TrafficFine.OwnerPaymentEvidenceUrls, request.TrafficFine.OwnerPaymentEvidenceTokens);
        var result = await _disputeService.CreateAsync(request, CurrentUserId(), ActorRole(), cancellationToken);
        return Success(result, "Dispute created.");
    }

    [Authorize(Roles = "Customer,Owner")]
    [HttpGet("my")]
    public async Task<ActionResult<ApiResponse<PagedResult<DisputeListItem>>>> GetMine(
        [FromQuery] DisputeListRequest request,
        CancellationToken cancellationToken)
    {
        var result = await _disputeService.GetMineAsync(CurrentUserId(), request, cancellationToken);
        return Success(result);
    }

    [Authorize(Roles = "Staff,Admin")]
    [HttpGet("staff")]
    public async Task<ActionResult<ApiResponse<PagedResult<DisputeListItem>>>> GetStaffQueue(
        [FromQuery] DisputeListRequest request,
        CancellationToken cancellationToken)
    {
        var result = await _disputeService.GetStaffQueueAsync(request, cancellationToken);
        return Success(result);
    }

    [HttpGet("{id:long}")]
    public async Task<ActionResult<ApiResponse<DisputeDetailResponse>>> GetById(
        long id,
        CancellationToken cancellationToken)
    {
        var result = await _disputeService.GetByIdAsync(id, CurrentUserId(), IsStaffOrAdmin(), cancellationToken);
        return Success(result);
    }

    [Authorize(Roles = "Staff,Admin")]
    [HttpPut("{id:long}/investigate")]
    public async Task<ActionResult<ApiResponse<DisputeDetailResponse>>> Investigate(long id, CancellationToken cancellationToken)
    {
        var result = await _disputeService.MarkInvestigatingAsync(id, CurrentUserId(), ActorRole(), cancellationToken);
        return Success(result, "Dispute moved to investigating.");
    }

    [HttpGet("{id:long}/pdf")]
    public async Task<IActionResult> DownloadPdf(long id, [FromServices] IDisputePdfGenerator generator, CancellationToken cancellationToken)
    {
        var detail = await _disputeService.GetByIdAsync(id, CurrentUserId(), IsStaffOrAdmin(), cancellationToken);
        Response.Headers.CacheControl = "no-store";
        return File(generator.Generate(detail), "application/pdf", $"MoveVN-tranh-chap-{id}.pdf");
    }

    [Authorize(Roles = "Staff,Admin")]
    [HttpPut("{id:long}/request-more-evidence")]
    public async Task<ActionResult<ApiResponse<DisputeDetailResponse>>> RequestMoreEvidence(
        long id,
        RequestMoreEvidenceRequest request,
        CancellationToken cancellationToken)
    {
        var result = await _disputeService.RequestMoreEvidenceAsync(id, CurrentUserId(), ActorRole(), request, cancellationToken);
        return Success(result, "Evidence requested.");
    }

    [Authorize(Roles = "Customer,Owner")]
    [HttpPut("{id:long}/evidence")]
    public async Task<ActionResult<ApiResponse<DisputeDetailResponse>>> AddEvidence(
        long id,
        AddDisputeEvidenceRequest request,
        CancellationToken cancellationToken)
    {
        ValidateUploadedEvidence(request.EvidenceUrls, request.EvidenceUploadTokens);
        var result = await _disputeService.AddEvidenceAsync(id, CurrentUserId(), ActorRole(), request, cancellationToken);
        return Success(result, "Evidence submitted.");
    }

    [Authorize(Roles = "Staff,Admin")]
    [HttpPut("{id:long}/resolve")]
    public async Task<ActionResult<ApiResponse<DisputeDetailResponse>>> Resolve(
        long id,
        ResolveDisputeRequest request,
        CancellationToken cancellationToken)
    {
        var result = await _disputeService.ResolveAsync(id, CurrentUserId(), ActorRole(), request, cancellationToken);
        return Success(result, "Dispute resolved.");
    }

    [Authorize(Roles = "Staff,Customer,Owner")]
    [HttpPut("{id:long}/escalate")]
    public async Task<ActionResult<ApiResponse<DisputeDetailResponse>>> Escalate(
        long id,
        ResolveDisputeRequest request,
        CancellationToken cancellationToken)
    {
        var result = await _disputeService.EscalateAsync(id, CurrentUserId(), ActorRole(), request, cancellationToken);
        return Success(result, "Dispute escalated.");
    }

    [Authorize(Roles = "Admin")]
    [HttpPut("{id:long}/admin-override")]
    public async Task<ActionResult<ApiResponse<DisputeDetailResponse>>> AdminOverride(
        long id,
        ResolveDisputeRequest request,
        CancellationToken cancellationToken)
    {
        var result = await _disputeService.AdminOverrideAsync(id, CurrentUserId(), ActorRole(), request, cancellationToken);
        return Success(result, "Admin override applied.");
    }

    [Authorize(Roles = "Customer,Owner")]
    [HttpPut("{id:long}/confirm-external-settlement")]
    public async Task<ActionResult<ApiResponse<DisputeDetailResponse>>> ConfirmExternalSettlement(
        long id,
        ConfirmExternalSettlementRequest request,
        CancellationToken cancellationToken)
    {
        var result = await _disputeService.ConfirmExternalSettlementAsync(id, CurrentUserId(), ActorRole(), request, cancellationToken);
        return Success(result, "External settlement confirmed.");
    }

    [Authorize(Roles = "Customer,Owner")]
    [HttpPut("{id:long}/accept-resolution")]
    public async Task<ActionResult<ApiResponse<DisputeDetailResponse>>> AcceptResolution(
        long id, ConfirmExternalSettlementRequest request, CancellationToken cancellationToken)
    {
        return Success(await _disputeService.AcceptResolutionAsync(id, CurrentUserId(), ActorRole(), request, cancellationToken));
    }

    [Authorize(Roles = "Admin")]
    [HttpPut("{id:long}/admin-close")]
    public async Task<ActionResult<ApiResponse<DisputeDetailResponse>>> AdminClose(
        long id,
        AdminCloseDisputeRequest request,
        CancellationToken cancellationToken)
    {
        var result = await _disputeService.AdminCloseAsync(id, CurrentUserId(), request, cancellationToken);
        return Success(result, "Dispute closed by admin.");
    }

    [Authorize(Roles = "Staff,Admin")]
    [HttpPut("{id:long}/traffic-fine/verify")]
    public async Task<ActionResult<ApiResponse<DisputeDetailResponse>>> VerifyTrafficFine(long id, TrafficFineActionRequest request, CancellationToken ct)
    {
        await _trafficFines.VerifyAsync(id, CurrentUserId(), ActorRole(), request, ct);
        return Success(await _disputeService.GetByIdAsync(id, CurrentUserId(), true, ct));
    }

    [Authorize(Roles = "Customer,Owner")]
    [HttpPut("{id:long}/traffic-fine/respond")]
    public async Task<ActionResult<ApiResponse<DisputeDetailResponse>>> RespondTrafficFine(long id, RespondTrafficFineRequest request, CancellationToken ct)
    {
        await _trafficFines.RespondAsync(id, CurrentUserId(), request, ct);
        return Success(await _disputeService.GetByIdAsync(id, CurrentUserId(), false, ct));
    }

    [Authorize(Roles = "Customer,Owner")]
    [HttpPut("{id:long}/traffic-fine/payment-proof")]
    public async Task<ActionResult<ApiResponse<DisputeDetailResponse>>> SubmitTrafficFinePayment(long id, SubmitTrafficFinePaymentRequest request, CancellationToken ct)
    {
        ValidateUploadedEvidence(request.EvidenceUrls, request.EvidenceUploadTokens);
        await _trafficFines.SubmitPaymentAsync(id, CurrentUserId(), request, ct);
        return Success(await _disputeService.GetByIdAsync(id, CurrentUserId(), false, ct));
    }

    [Authorize(Roles = "Staff,Admin")]
    [HttpPut("{id:long}/traffic-fine/review-payment")]
    public async Task<ActionResult<ApiResponse<DisputeDetailResponse>>> ReviewTrafficFinePayment(long id, ReviewTrafficFinePaymentRequest request, CancellationToken ct)
    {
        await _trafficFines.ReviewPaymentAsync(id, CurrentUserId(), ActorRole(), request, ct);
        return Success(await _disputeService.GetByIdAsync(id, CurrentUserId(), true, ct));
    }

    [Authorize(Roles = "Staff,Admin")]
    [HttpPut("{id:long}/traffic-fine/reject")]
    public async Task<ActionResult<ApiResponse<DisputeDetailResponse>>> RejectTrafficFine(long id, TrafficFineActionRequest request, CancellationToken ct)
    {
        await _trafficFines.RejectAsync(id, CurrentUserId(), ActorRole(), request, ct);
        return Success(await _disputeService.GetByIdAsync(id, CurrentUserId(), true, ct));
    }

    [Authorize(Roles = "Customer,Owner")]
    [HttpPut("{id:long}/traffic-fine/confirm-owner-receipt")]
    public async Task<ActionResult<ApiResponse<DisputeDetailResponse>>> ConfirmTrafficFineOwnerReceipt(long id, TrafficFineActionRequest request, CancellationToken ct)
    {
        await _trafficFines.ConfirmOwnerReceiptAsync(id, CurrentUserId(), request, ct);
        return Success(await _disputeService.GetByIdAsync(id, CurrentUserId(), false, ct));
    }

    private long CurrentUserId()
        => _currentUser.UserId!.Value;

    private sealed record EvidenceReceipt(long UserId, string Url, DateTime ExpiresAt);

    private void ValidateUploadedEvidence(string? evidenceUrls, List<string> tokens)
    {
        var urls = (evidenceUrls ?? "").Split(['\n', '\r', ','], StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries);
        if (urls.Length == 0) return;
        if (urls.Length > 6 || tokens is null || tokens.Count != urls.Length)
            throw new MoveVN.Application.Common.Exceptions.ValidationException(["Upload at most six evidence images before submitting."]);
        try
        {
            var receipts = tokens.Select(token => JsonSerializer.Deserialize<EvidenceReceipt>(_evidenceProtector.Unprotect(token))).ToList();
            if (receipts.Any(receipt => receipt is null || receipt.UserId != CurrentUserId() || receipt.ExpiresAt < DateTime.UtcNow)
                || !urls.Order().SequenceEqual(receipts.Select(receipt => receipt!.Url).Order()))
                throw new CryptographicException();
        }
        catch (Exception exception) when (exception is CryptographicException or JsonException or ArgumentException)
        {
            throw new MoveVN.Application.Common.Exceptions.ValidationException(["Evidence upload is invalid or expired. Upload the images again."]);
        }
    }

    private static bool IsSupportedImage(byte[] header, int length)
        => length >= 12 && ((header[0] == 0xff && header[1] == 0xd8 && header[2] == 0xff)
            || header.AsSpan(0, 8).SequenceEqual(new byte[] { 137, 80, 78, 71, 13, 10, 26, 10 })
            || (header.AsSpan(0, 4).SequenceEqual("RIFF"u8) && header.AsSpan(8, 4).SequenceEqual("WEBP"u8)));

    private bool IsStaffOrAdmin()
        => User.IsInRole("Staff") || User.IsInRole("Admin");

    private string ActorRole()
    {
        if (User.IsInRole("Admin")) return "Admin";
        if (User.IsInRole("Staff")) return "Staff";
        if (User.IsInRole("Owner")) return "Owner";
        return "Customer";
    }

    private static string? ValidateEvidenceImages(List<IFormFile>? images)
    {
        if (images is null || images.Count == 0) return "Vui lòng chọn ít nhất 1 ảnh bằng chứng.";
        if (images.Count > 6) return "Chỉ được tải tối đa 6 ảnh bằng chứng mỗi lần.";

        var allowedExtensions = new[] { ".jpg", ".jpeg", ".png", ".webp" };
        const int maxSize = 5 * 1024 * 1024;
        foreach (var image in images)
        {
            if (image.Length == 0) return "Ảnh bằng chứng không được rỗng.";
            if (image.Length > maxSize) return "Mỗi ảnh bằng chứng phải dưới 5MB.";
            if (!allowedExtensions.Contains(Path.GetExtension(image.FileName).ToLowerInvariant()))
            {
                return "Chỉ hỗ trợ ảnh JPG, PNG hoặc WebP.";
            }
        }

        return null;
    }
}
