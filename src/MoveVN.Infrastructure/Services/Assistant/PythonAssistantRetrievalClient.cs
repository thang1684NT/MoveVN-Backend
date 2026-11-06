using Microsoft.EntityFrameworkCore;
using MoveVN.Application.Modules.Assistant;
using MoveVN.Infrastructure.Persistence;

namespace MoveVN.Infrastructure.Services.Assistant;

public sealed class PythonAssistantRetrievalClient(AppDbContext db, HttpAssistantClient client) : IAssistantRetrievalClient
{
    public async Task<IReadOnlyList<AssistantRetrievalHit>> RetrieveAsync(string query, CancellationToken ct)
    {
        if (db.Database.IsNpgsql()) return await client.RetrieveIndexedAsync(query, ct);
        // C# owns CMS access; Python owns chunking and relevance ranking.
        var pages = await db.CmsPages.AsNoTracking().Where(x => x.IsActive && x.Status == "PUBLISHED").OrderBy(x => x.Id).ToListAsync(ct);
        var documents = pages.Select(x => new AssistantPolicyDocument(x.Id, x.Version, x.Title, x.Content) {
            PolicyKey = x.PolicyKey, PolicyScope = x.PolicyScope, EffectiveFromUtc = x.EffectiveFromUtc, EffectiveToUtc = x.EffectiveToUtc,
            SupersedesPageId = x.SupersedesPageId, ContentHash = MoveVN.Application.Modules.CmsPages.Services.CmsPolicyResolver.ContentHash(x.Content) }).ToList();
        return await client.RetrieveAsync(query, documents, ct);
    }
}
