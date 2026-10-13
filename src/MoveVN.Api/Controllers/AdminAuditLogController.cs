using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using MoveVN.Application.Common.Models;
using MoveVN.Application.Interfaces;
using MoveVN.Application.Modules.AuditLogs.DTOs;
using MoveVN.Application.Modules.AuditLogs.Interfaces;

namespace MoveVN.Api.Controllers;

[Authorize(Roles = "Admin")]
[ApiController]
[Route("api/admin/audit-logs")]
public class AdminAuditLogController : BaseApiController
{
    private readonly IAuditLogService _auditLogService;
    private readonly IAuditLogTargetResolver _targetResolver;
    private readonly IUserRepository _users;
    private readonly IAuditDeliveryMonitor? _delivery;

    public AdminAuditLogController(IAuditLogService auditLogService, IAuditLogTargetResolver targetResolver, IUserRepository users, IAuditDeliveryMonitor? delivery = null)
    {
        _auditLogService = auditLogService;
        _targetResolver = targetResolver;
        _users = users;
        _delivery = delivery;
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
        var targets = await _targetResolver.ResolveAsync(items, ct);
        var missingNameIds = items.Where(log => log.ActorId is > 0 && string.IsNullOrWhiteSpace(log.ActorName))
            .Select(log => log.ActorId!.Value).Distinct().ToArray();
        var names = missingNameIds.Length == 0 ? new Dictionary<long, string>()
            : (await _users.GetUsersByIdsAsync(missingNameIds, ct))
                .Where(user => !string.IsNullOrWhiteSpace(user.FullName))
                .ToDictionary(user => user.Id, user => user.FullName.Trim());
        var dtos = items.Select(log => new AuditLogItem(
            log.Id, log.ActorId, log.ActorRole, log.Action,
            log.EntityType, log.EntityId, log.OldValue, log.NewValue,
            log.IpAddress, log.Timestamp,
            log.EntityId.HasValue ? targets.GetValueOrDefault((log.EntityType, log.EntityId.Value)) : null,
            !string.IsNullOrWhiteSpace(log.ActorName) ? log.ActorName.Trim()
                : log.ActorId is > 0 ? names.GetValueOrDefault(log.ActorId.Value) : null,
            log.CorrelationId, log.Source, log.Outcome, log.UserAgent)).ToList();
        var pendingAuditCount = _delivery is null ? 0 : await _delivery.GetPendingCountAsync(ct);
        return Success<object>(new { items = dtos, totalCount, page, pageSize, pendingAuditCount });
    }
}
