using System.Globalization;
using System.Text;
using System.Text.RegularExpressions;
using Microsoft.EntityFrameworkCore;
using MoveVN.Application.Modules.Assistant;
using MoveVN.Infrastructure.Persistence;

namespace MoveVN.Infrastructure.Services.Assistant;

// Lexical retrieval for the existing CMS. Embedding/vector retrieval can replace this interface later.
public sealed class CmsAssistantRetrievalClient(AppDbContext db) : IAssistantRetrievalClient
{
    private static readonly HashSet<string> StopWords = new("toi ban minh la va cua cho co khong gi nao ve voi can hay duoc mot nhung cac khi thi se de xin chao movevn".Split(' '));

    public async Task<IReadOnlyList<AssistantRetrievalHit>> RetrieveAsync(string query, CancellationToken ct)
    {
        var terms = Regex.Matches(Normalize(query), @"[a-z0-9]+")
            .Select(x => x.Value).Where(x => x.Length > 1 && !StopWords.Contains(x)).Distinct().Take(20).ToArray();
        if (terms.Length == 0) return [];
        var candidates = new List<(AssistantRetrievalHit Hit, int Score)>();
        await foreach (var page in db.CmsPages.AsNoTracking().Where(x => x.IsActive)
            .OrderBy(x => x.Id).Select(x => new { x.Id, x.Version, x.Title, x.Content }).AsAsyncEnumerable().WithCancellation(ct))
        {
            var title = Normalize(page.Title);
            // Excerpts remain exact substrings so the processor can verify them against current CMS content.
            for (var start = 0; start < page.Content.Length; start += 1600)
            {
                var excerpt = page.Content.Substring(start, Math.Min(2000, page.Content.Length - start));
                var text = Normalize(excerpt);
                var matches = terms.Count(text.Contains);
                if (matches == 0) continue;
                var score = matches * 3 + terms.Count(title.Contains) * 2;
                candidates.Add((new(page.Id, page.Version, excerpt), score));
                if (candidates.Count > 12) candidates = candidates.OrderByDescending(x => x.Score).Take(6).ToList();
            }
        }
        return candidates.OrderByDescending(x => x.Score).Take(6).Select(x => x.Hit).ToList();
    }

    private static string Normalize(string value)
    {
        var normalized = value.ToLowerInvariant().Replace('\u0111', 'd').Normalize(NormalizationForm.FormD);
        return new string(normalized.Where(x => CharUnicodeInfo.GetUnicodeCategory(x) != UnicodeCategory.NonSpacingMark).ToArray());
    }
}
