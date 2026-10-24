using System.ComponentModel.DataAnnotations;
using System.IdentityModel.Tokens.Jwt;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using MongoDB.Driver;
using Microsoft.EntityFrameworkCore;
using MoveVN.Application.Modules.Auth.Interfaces;
using MoveVN.Domain.Documents;
using MoveVN.Infrastructure.Persistence.Mongo;
using MoveVN.Infrastructure.Persistence;

namespace MoveVN.Api.Controllers;

[Authorize]
[Route("api/notifications/push-devices")]
public sealed class PushDevicesController(MongoDbContext mongo, AppDbContext db, ICurrentUserContext currentUser) : BaseApiController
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
        var sessionId = await db.RefreshTokens.AsNoTracking()
            .Where(x => x.UserId == userId && x.AccessTokenJti == jti && x.RevokedAt == null && x.ExpiresAt > DateTime.UtcNow)
            .Select(x => x.SessionId).FirstOrDefaultAsync(ct);
        if (string.IsNullOrWhiteSpace(sessionId)) return Unauthorized();
        var owner = userId.ToString(System.Globalization.CultureInfo.InvariantCulture);
        // A shared phone/token must never keep receiving the previous account's alerts.
        await mongo.PushTokens.UpdateManyAsync(x => (x.DeviceId == request.DeviceId || x.FcmToken == request.Token) && x.UserId != owner,
            Builders<PushTokenDocument>.Update.Set(x => x.IsActive, false), cancellationToken: ct);
        var now = DateTime.UtcNow;
        await mongo.PushTokens.UpdateOneAsync(x => x.UserId == owner && x.DeviceId == request.DeviceId,
            Builders<PushTokenDocument>.Update.Set(x => x.FcmToken, request.Token).Set(x => x.Platform, request.Platform)
                .Set(x => x.SessionId, sessionId)
                .Set(x => x.IsActive, true).Set(x => x.LastUsedAt, now)
                .SetOnInsert(x => x.UserId, owner).SetOnInsert(x => x.DeviceId, request.DeviceId).SetOnInsert(x => x.CreatedAt, now),
            new UpdateOptions { IsUpsert = true }, ct);
        return Ok();
    }

    [HttpDelete("{deviceId}")]
    public async Task<IActionResult> Unregister(string deviceId, CancellationToken ct)
    {
        if (currentUser.UserId is not long userId) return Unauthorized();
        var owner = userId.ToString(System.Globalization.CultureInfo.InvariantCulture);
        await mongo.PushTokens.UpdateManyAsync(x => x.UserId == owner && x.DeviceId == deviceId,
            Builders<PushTokenDocument>.Update.Set(x => x.IsActive, false), cancellationToken: ct);
        return NoContent();
    }
}
