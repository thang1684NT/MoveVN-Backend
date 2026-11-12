using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using MoveVN.Application.Common.Models;
using MoveVN.Application.Modules.Notifications.DTOs;
using MoveVN.Application.Modules.Notifications.Interfaces;

namespace MoveVN.Api.Controllers.Admin;

[Authorize(Roles = "Admin")]
[ApiController]
[Route("api/admin/notification-logs")]
public class NotificationLogsController(INotificationLogService service) : BaseApiController
{
    [HttpGet("emails")]
    public async Task<ActionResult<ApiResponse<PagedResult<EmailLogListItemResponse>>>> GetEmails(
        [FromQuery] string? keyword, [FromQuery] string? status, [FromQuery] string? emailType,
        [FromQuery] long? emailAccountId,
        [FromQuery] DateTime? fromDate, [FromQuery] DateTime? toDate, [FromQuery] int page = 1,
        [FromQuery] int pageSize = 10, CancellationToken cancellationToken = default)
    {
        try { return Success(await service.GetEmailsAsync(keyword, status, emailType, emailAccountId, fromDate, toDate, page, pageSize, cancellationToken)); }
        catch (NotificationLogDateException ex) { return BadRequest(ApiResponse<object>.Failed("NOTIFICATION_LOG_DATE_RANGE_INVALID", ex.Message)); }
    }

    [HttpGet("emails/{id:long}")]
    public async Task<ActionResult<ApiResponse<EmailLogDetailResponse>>> GetEmailDetail(long id, CancellationToken cancellationToken = default)
    {
        var item = await service.GetEmailAsync(id, cancellationToken);
        return item == null ? NotFound(ApiResponse<EmailLogDetailResponse>.Failed("NOTIFICATION_LOG_EMAIL_NOT_FOUND", "Email log was not found.")) : Success(item);
    }

    [HttpPost("emails/{id:long}/content")]
    public async Task<ActionResult<ApiResponse<EmailLogDetailResponse>>> RevealEmailContent(long id, [FromBody] RevealEmailContentRequest request, CancellationToken cancellationToken = default)
    {
        var item = await service.RevealEmailAsync(id, request.PinCode, cancellationToken);
        return item == null ? NotFound(ApiResponse<EmailLogDetailResponse>.Failed("NOTIFICATION_LOG_EMAIL_NOT_FOUND", "Email log was not found.")) : Success(item);
    }

    [HttpGet("in-app")]
    public async Task<ActionResult<ApiResponse<PagedResult<InAppNotificationLogListItemResponse>>>> GetInAppNotifications(
        [FromQuery] string? keyword, [FromQuery] string? type, [FromQuery] string? channel, [FromQuery] bool? isRead,
        [FromQuery] DateTime? fromDate, [FromQuery] DateTime? toDate, [FromQuery] int page = 1,
        [FromQuery] int pageSize = 10, CancellationToken cancellationToken = default)
    {
        try { return Success(await service.GetInAppAsync(keyword, type, channel, isRead, fromDate, toDate, page, pageSize, cancellationToken)); }
        catch (NotificationLogDateException ex) { return BadRequest(ApiResponse<object>.Failed("NOTIFICATION_LOG_DATE_RANGE_INVALID", ex.Message)); }
    }
}
