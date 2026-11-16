using System.ComponentModel.DataAnnotations;
using System.IdentityModel.Tokens.Jwt;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using MoveVN.Application.Modules.Auth.Interfaces;
using MoveVN.Application.Modules.Notifications.Interfaces;

namespace MoveVN.Api.Controllers;

[Authorize]
[Route("api/notifications/push-devices")]
public sealed class PushDevicesController(IRemotePushService push, ICurrentUserContext currentUser) : BaseApiController
{
    public sealed class RegisterDeviceRequest
    {
        [Required, StringLength(100, MinimumLength = 8)] public string DeviceId { get; set; } = "";
        [Required, RegularExpression(@"^(ExponentPushToken|ExpoPushToken)\[[A-Za-z0-9_-]+\]$")]
        [StringLength(256)] public string Token { get; set; } = "";
        [Required, RegularExpression("^(android|ios)$")] public string Platform { get; set; } = "";
    }

    [HttpPut]
    public async Task<IActionResult> Register(RegisterDeviceRequest request, CancellationToken ct)
    {
        if (currentUser.UserId is not long userId) return Unauthorized();
        var jti = User.FindFirst(JwtRegisteredClaimNames.Jti)?.Value;
        if (!await push.RegisterAsync(userId, jti, request.DeviceId, request.Token, request.Platform, ct)) return Unauthorized();
        return Ok();
    }

    [HttpDelete("{deviceId}")]
    public async Task<IActionResult> Unregister(string deviceId, CancellationToken ct)
    {
        if (currentUser.UserId is not long userId) return Unauthorized();
        await push.UnregisterAsync(userId, deviceId, ct);
        return NoContent();
    }
}
