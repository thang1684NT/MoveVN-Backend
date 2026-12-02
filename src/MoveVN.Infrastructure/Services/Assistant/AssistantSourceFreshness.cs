using Microsoft.EntityFrameworkCore;
using MoveVN.Application.Modules.Assistant;
using MoveVN.Application.Modules.CmsPages.Services;
using MoveVN.Infrastructure.Persistence;

namespace MoveVN.Infrastructure.Services.Assistant;

public static class AssistantSourceFreshness
{
    public static async Task<bool> CurrentAsync(AppDbContext db, IReadOnlyList<AssistantSource> sources, CancellationToken ct)
    {
        if (sources.Count == 0) return true;
        var ids = sources.Select(s => s.Id).Distinct().ToArray();
        var keys = sources.Select(s => s.PolicyKey).Where(key => !string.IsNullOrWhiteSpace(key)).ToArray();
        var candidates = await db.CmsPages.AsNoTracking().Where(p => ids.Contains(p.Id) || keys.Contains(p.PolicyKey)).ToListAsync(ct);
        try
        {
            return sources.All(s => CmsPolicyResolver.Resolve(candidates, DateTime.UtcNow, s.PolicyScope ?? "public")
                .Any(p => p.Id == s.Id && p.Version == s.Version && p.Slug == s.Slug
                    && p.Content.Contains(s.Excerpt, StringComparison.Ordinal)
                    && (s.ContentHash == null || s.ContentHash == CmsPolicyResolver.ContentHash(p.Content))));
        }
        catch (AssistantProviderException) { return false; }
    }
}
