using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.RateLimiting;
using MoveVN.Application.Common.Models;
using MoveVN.Application.Modules.Assistant;
using MoveVN.Application.Modules.Auth.Interfaces;
using MoveVN.Infrastructure.Services.Assistant;

namespace MoveVN.Api.Controllers;

[Authorize(Roles = "Customer")]
[Route("api/assistant")]
public sealed class AssistantDraftController(BookingDraftService drafts, ConversationContextStore state, ICurrentUserContext user) : BaseApiController
{
    [HttpGet("conversations/{id:guid}/draft")]
    public async Task<ActionResult<ApiResponse<DraftResponse?>>> Get(Guid id, CancellationToken ct) => Success(await drafts.GetAsync(id, user.UserId!.Value, ct));

    [HttpGet("conversations/{id:guid}/state")]
    public async Task<ActionResult<ApiResponse<ConversationState>>> State(Guid id, CancellationToken ct) => Success(await state.LoadAsync(id, user.UserId!.Value, ct));

    [HttpPatch("conversations/{id:guid}/draft")]
    [EnableRateLimiting("AssistantWrite")]
    public async Task<ActionResult<ApiResponse<DraftResponse>>> Patch(Guid id, PatchDraftRequest request, CancellationToken ct) =>
        Success(await drafts.PatchAsync(id, user.UserId!.Value, request.Version, request.Patch, ct, OperationId()));

    [HttpPost("conversations/{id:guid}/draft/prepare")]
    [EnableRateLimiting("AssistantWrite")]
    public async Task<ActionResult<ApiResponse<DraftResponse>>> Prepare(Guid id, [FromBody] PrepareDraftRequest request, CancellationToken ct) =>
        Success(await drafts.PrepareAsync(id, user.UserId!.Value, request.Version, ct, OperationId()));

    [HttpPost("actions/{token}/confirm")]
    [EnableRateLimiting("AssistantWrite")]
    public async Task<ActionResult<ApiResponse<ConfirmActionResponse>>> Confirm(string token, ConfirmActionRequest request, CancellationToken ct) =>
        Success(await drafts.ConfirmAsync(token, user.UserId!.Value, request, ct, OperationId()));

    [HttpPost("conversations/{id:guid}/draft/payment-link")]
    [EnableRateLimiting("AssistantWrite")]
    public async Task<ActionResult<ApiResponse<object>>> Payment(Guid id, CancellationToken ct) => Success(await drafts.PaymentLinkAsync(id, user.UserId!.Value, ct, OperationId()));

    [HttpGet("payments/{bookingId:long}/status")]
    public async Task<ActionResult<ApiResponse<object>>> PaymentStatus(long bookingId, CancellationToken ct) =>
        Success(await drafts.PaymentStatusAsync(bookingId, user.UserId!.Value, ct));

    private Guid? OperationId()
    {
        var value = Request.Headers["Idempotency-Key"].ToString();
        if (string.IsNullOrEmpty(value)) return null;
        if (!Guid.TryParse(value, out var id) || id == Guid.Empty)
            throw new MoveVN.Application.Common.Exceptions.ValidationException(["Idempotency-Key phải là UUID hợp lệ."]);
        return id;
    }
}
public record PrepareDraftRequest(int Version);
