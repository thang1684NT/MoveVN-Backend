using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using MoveVN.Application.Common.Models;
using MoveVN.Application.Modules.Auth.Interfaces;
using MoveVN.Application.Modules.SupportQuality;

namespace MoveVN.Api.Controllers;

[Authorize]
[Route("api/support-quality")]
public sealed class SupportQualityController(ISupportQualityService service, ICurrentUserContext user) : BaseApiController
{
    private long UserId => user.UserId ?? throw new SupportQualityException(401, "Phiên đăng nhập không hợp lệ.");
    private bool Admin => User.IsInRole("Admin");
    [Authorize(Roles = "Admin")]
    [HttpGet("policies")]
    public Task<IActionResult> Policies(CancellationToken ct) => Handle(() => service.PoliciesAsync(ct));
    [Authorize(Roles = "Admin")]
    [HttpPut("policies/{priority}")]
    public Task<IActionResult> SavePolicy(string priority, SaveSlaPolicyRequest request, CancellationToken ct)
        => Handle(() => service.SavePolicyAsync(UserId, priority, request, ct));
    [Authorize(Roles = "Admin,Staff")]
    [HttpGet("queue")]
    public Task<IActionResult> Queue([FromQuery] QualityQuery q, CancellationToken ct) => Handle(() => service.QueueAsync(UserId, Admin, q, ct));
    [Authorize(Roles = "Admin,Staff")]
    [HttpGet("report")]
    public Task<IActionResult> Report([FromQuery] QualityQuery q, CancellationToken ct) => Handle(() => service.ReportAsync(UserId, Admin, q, ct));
    [Authorize(Roles = "Admin,Staff")]
    [HttpGet("staff")]
    public Task<IActionResult> Staff(CancellationToken ct) => Handle(() => service.StaffAsync(UserId, Admin, ct));
    [HttpGet("tickets/{id:long}")]
    public Task<IActionResult> Ticket(long id, CancellationToken ct)
        => Handle(() => service.TicketAsync(id, UserId, Admin || User.IsInRole("Staff"), ct));
    [HttpPost("tickets/{id:long}/feedback")]
    public Task<IActionResult> Feedback(long id, TicketFeedbackRequest request, CancellationToken ct)
        => Handle(() => service.RateAsync(id, UserId, request, ct), 201);
    private async Task<IActionResult> Handle<T>(Func<Task<T>> action, int status = 200)
    {
        try { return StatusCode(status, ApiResponse<T>.Succeeded(await action())); }
        catch (SupportQualityException ex) { return StatusCode(ex.StatusCode, ApiResponse<object>.Failed("SUPPORT_QUALITY_ERROR", ex.Message)); }
    }
}
