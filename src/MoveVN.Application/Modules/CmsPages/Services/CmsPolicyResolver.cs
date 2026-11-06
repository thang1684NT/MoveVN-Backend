using System.Security.Cryptography;
using System.Text;
using MoveVN.Application.Modules.Assistant;
using MoveVN.Domain.Entities;

namespace MoveVN.Application.Modules.CmsPages.Services;

public static class CmsPolicyResolver
{
    public static string ContentHash(string content) => Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(content)));
    public static IReadOnlyList<CmsPage> Resolve(IEnumerable<CmsPage> pages, DateTime now, string scope = "public")
    {
        var eligible = pages.Where(p => p.IsActive && p.Status == CmsPageStatus.Published
            && (!p.EffectiveFromUtc.HasValue || p.EffectiveFromUtc <= now)
            && (!p.EffectiveToUtc.HasValue || p.EffectiveToUtc > now)
            && (p.PolicyScope.Equals("public", StringComparison.OrdinalIgnoreCase) || p.PolicyScope.Equals(scope, StringComparison.OrdinalIgnoreCase))).ToList();
        // Supersession is explicit and only applies inside the same policy identity/scope.
        var superseded = eligible.Where(p => p.SupersedesPageId.HasValue).Where(p => eligible.Any(old => old.Id == p.SupersedesPageId
                && !string.IsNullOrWhiteSpace(p.PolicyKey) && p.PolicyKey == old.PolicyKey && p.PolicyScope == old.PolicyScope))
            .Select(p => p.SupersedesPageId!.Value).ToHashSet();
        var result = eligible.Where(p => !superseded.Contains(p.Id)).ToList();
        if (eligible.Where(p => !string.IsNullOrWhiteSpace(p.PolicyKey)).GroupBy(p => (p.PolicyKey, p.PolicyScope))
            .Any(group => !result.Any(p => p.PolicyKey == group.Key.PolicyKey && p.PolicyScope == group.Key.PolicyScope)))
            throw new AssistantProviderException("AI_POLICY_CONFLICT");
        if (result.Where(p => !string.IsNullOrWhiteSpace(p.PolicyKey)).GroupBy(p => (p.PolicyKey, p.PolicyScope)).Any(g => g.Count() > 1))
            throw new AssistantProviderException("AI_POLICY_CONFLICT");
        return result;
    }
}
