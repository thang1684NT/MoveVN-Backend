using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.RateLimiting;
using MoveVN.Application.Common.Models;
using MoveVN.Application.Modules.Assistant;
using MoveVN.Application.Modules.Auth.Interfaces;

namespace MoveVN.Api.Controllers;

[Authorize]
[Route("api/assistant/conversations")]
public sealed class AssistantController(IAssistantService assistant, ICurrentUserContext currentUser) : BaseApiController
{
    private long UserId => currentUser.UserId!.Value;

    [HttpPost]
    [EnableRateLimiting("AssistantWrite")]
    public async Task<ActionResult<ApiResponse<AssistantConversationResponse>>> Create(CancellationToken ct) =>
        Success(await assistant.CreateAsync(UserId, ct));

    [HttpGet]
    public async Task<ActionResult<ApiResponse<PagedResult<AssistantConversationResponse>>>> List(CancellationToken ct, int page = 1, int pageSize = 20) =>
        Success(await assistant.ListAsync(UserId, page, pageSize, ct));

    [HttpGet("{id:guid}/messages")]
    public async Task<ActionResult<ApiResponse<PagedResult<AssistantTimelineItem>>>> History(Guid id, CancellationToken ct, int page = 1, int pageSize = 50) =>
        Success(await assistant.HistoryAsync(id, UserId, User.IsInRole("Staff") || User.IsInRole("Admin"), page, pageSize, ct));

    [HttpPost("{id:guid}/messages")]
    [EnableRateLimiting("AssistantWrite")]
    public async Task<ActionResult<ApiResponse<AssistantMessageResponse>>> Send(Guid id, SendAssistantMessageRequest request, CancellationToken ct)
    {
        var result = await assistant.SendAsync(id, UserId, request, ct);
        return AcceptedAtAction(nameof(Message), new { id, messageId = result.Id }, ApiResponse<AssistantMessageResponse>.Succeeded(result));
    }

    [HttpGet("{id:guid}/messages/{messageId:guid}")]
    public async Task<ActionResult<ApiResponse<AssistantMessageResponse>>> Message(Guid id, Guid messageId, CancellationToken ct) =>
        Success(await assistant.GetMessageAsync(id, messageId, UserId, ct));

    [HttpPost("{id:guid}/handoff")]
    [Authorize(Roles = "Customer")]
    [EnableRateLimiting("AssistantWrite")]
    public async Task<ActionResult<ApiResponse<AssistantConversationResponse>>> Handoff(Guid id, AssistantHandoffRequest request, CancellationToken ct) =>
        Success(await assistant.HandoffAsync(id, UserId, request, ct));

    [HttpPost("{id:guid}/feedback")]
    public async Task<ActionResult<ApiResponse<object>>> Feedback(Guid id, AssistantFeedbackRequest request, CancellationToken ct)
    {
        await assistant.FeedbackAsync(id, UserId, request, ct);
        return Success<object>(null);
    }
}
