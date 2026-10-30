using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using MoveVN.Application.Common.Models;
using MoveVN.Application.Modules.Auth.Interfaces;
using MoveVN.Application.Modules.Owner.Calendar;

namespace MoveVN.Api.Controllers;

[Authorize(Roles = "Owner")]
[Route("api/owner/calendar")]
public sealed class OwnerCalendarController(IOwnerCalendarService service, ICurrentUserContext user) : BaseApiController
{
    [HttpGet]
    public async Task<ActionResult<ApiResponse<OwnerCalendarResponse>>> Get([FromQuery] OwnerCalendarRequest request, CancellationToken ct)
    {
        if (user.UserId is not > 0) return Unauthorized();
        try { return Success(await service.GetAsync(user.UserId.Value, request, ct)); }
        catch (ArgumentException ex) { return BadRequest(ApiResponse<OwnerCalendarResponse>.Failed("OWNER_CALENDAR_INVALID_FILTER", ex.Message)); }
    }
}
