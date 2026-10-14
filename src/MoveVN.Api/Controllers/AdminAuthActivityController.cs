using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using MoveVN.Application.Common.Models;
using MoveVN.Application.Modules.AuditLogs.Interfaces;

namespace MoveVN.Api.Controllers;

[Authorize(Roles = "Admin")]
[ApiController]
[Route("api/admin/auth-activities")]
public class AdminAuthActivityController(IAuthActivityService activities) : BaseApiController
{
    [HttpGet]
    public async Task<ActionResult<ApiResponse<object>>> GetPaged(
        [FromQuery] string? @event = null,
        [FromQuery] long? userId = null,
        [FromQuery] DateTime? from = null,
        [FromQuery] DateTime? to = null,
        [FromQuery] int page = 1,
        [FromQuery] int pageSize = 20,
        CancellationToken ct = default)
    {
        var (items, totalCount) = await activities.GetPagedAsync(@event, userId, from, to, page, pageSize, ct);
        return Success<object>(new { items, totalCount, page, pageSize });
    }
}
