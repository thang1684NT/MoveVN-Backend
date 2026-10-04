using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using MoveVN.Application.Common.Models;
using MoveVN.Application.Modules.AuditLogs.DTOs;
using MoveVN.Application.Modules.AuditLogs.Interfaces;

namespace MoveVN.Api.Controllers;

[Authorize(Roles = "Admin")]
[ApiController]
[Route("api/admin/audit-logs")]
public class AdminAuditLogController : BaseApiController
{
    private readonly IAuditLogService _auditLogService;

    public AdminAuditLogController(IAuditLogService auditLogService)
    {
        _auditLogService = auditLogService;
    }

    [HttpGet]
    public async Task<ActionResult<ApiResponse<object>>> GetPaged(
        [FromQuery] string? entityType = null,
        [FromQuery] string? action = null,
        [FromQuery] DateTime? from = null,
        [FromQuery] DateTime? to = null,
        [FromQuery] int page = 1,
        [FromQuery] int pageSize = 20,
        CancellationToken ct = default)
    {
        var (items, totalCount) = await _auditLogService.GetPagedAsync(entityType, action, from, to, page, pageSize, ct);
        var dtos = items.Select(log => new AuditLogItem(
            log.Id, log.ActorId, log.ActorRole, log.Action,
            log.EntityType, log.EntityId, log.OldValue, log.NewValue,
            log.IpAddress, log.Timestamp)).ToList();
        return Success<object>(new { items = dtos, totalCount, page, pageSize });
    }
}
