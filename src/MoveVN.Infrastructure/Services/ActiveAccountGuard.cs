using System.Security.Claims;
using Microsoft.EntityFrameworkCore;
using MoveVN.Infrastructure.Persistence;

namespace MoveVN.Infrastructure.Services;

public static class ActiveAccountGuard
{
    // Account status remains authoritative even if an old Redis JWT session is still cached.
    public static Task<bool> IsActiveAsync(ClaimsPrincipal? principal, AppDbContext db, CancellationToken ct)
    {
        var value = principal?.FindFirst(ClaimTypes.NameIdentifier)?.Value ?? principal?.FindFirst("sub")?.Value;
        return long.TryParse(value, out var id) && id > 0
            ? db.Users.AsNoTracking().AnyAsync(x => x.Id == id && x.Status == "Active", ct)
            : Task.FromResult(false);
    }
}
