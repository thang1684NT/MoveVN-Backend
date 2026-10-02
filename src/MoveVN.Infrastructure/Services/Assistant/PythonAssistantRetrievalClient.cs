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
        var documents = await db.CmsPages.AsNoTracking().Where(x => x.IsActive).OrderBy(x => x.Id)
            .Select(x => new AssistantPolicyDocument(x.Id, x.Version, x.Title, x.Content)).ToListAsync(ct);
        return await client.RetrieveAsync(query, documents, ct);
    }
}
