using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using MoveVN.Application.Common.Models;
using MoveVN.Application.Modules.Auth.Interfaces;
using MoveVN.Infrastructure.Services.Assistant;

namespace MoveVN.Api.Controllers;

[Authorize(Roles = "Admin")]
[Route("api/assistant/admin")]
public sealed class AssistantAdminController(AssistantRolloutService rollout, ICurrentUserContext user, AssistantDocumentSession documents) : BaseApiController
{
    [HttpGet("rollout")]
    public async Task<ActionResult<ApiResponse<AssistantRolloutOptions>>> Get(CancellationToken ct) => Success(await rollout.GetAsync(ct));

    [HttpPut("rollout")]
    public async Task<ActionResult<ApiResponse<AssistantRolloutOptions>>> Save(AssistantRolloutOptions options, CancellationToken ct) =>
        Success(await rollout.SaveAsync(options, user.UserId!.Value, ct));

    [HttpGet("metrics")]
    public async Task<ActionResult<ApiResponse<AssistantRuntimeMetrics>>> Metrics(CancellationToken ct, int windowMinutes = 60) =>
        Success(await rollout.MetricsAsync(windowMinutes, ct));

    [HttpGet("promotion-readiness")]
    public async Task<ActionResult<ApiResponse<AssistantPromotionReadiness>>> Readiness(CancellationToken ct) =>
        Success(await rollout.PromotionReadinessAsync(ct));

    [HttpPost("conversations/{id:guid}/recover")]
    public async Task<ActionResult<ApiResponse<object>>> Recover(Guid id, RecoveryRequest request, CancellationToken ct)
    {
        if (!request.Confirmed) throw new MoveVN.Application.Common.Exceptions.ValidationException(["Cần xác nhận phục hồi hội thoại."]);
        await documents.RecoverAsync(id, ct);
        return Success<object>(new { recovered = true });
    }
}
public sealed record RecoveryRequest(bool Confirmed);
