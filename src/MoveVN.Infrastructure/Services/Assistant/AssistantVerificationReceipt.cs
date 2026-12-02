using System.Globalization;
using System.Security.Cryptography;
using System.Text;
using MoveVN.Application.Modules.Assistant;

namespace MoveVN.Infrastructure.Services.Assistant;

/// <summary>A trusted internal response header, bound to exact prose and source snapshots.</summary>
public static class AssistantVerificationReceipt
{
    public static string Create(string content, IReadOnlyList<AssistantSource> sources, string question = "")
    {
        using var hash = IncrementalHash.CreateHash(HashAlgorithmName.SHA256);
        void Add(string value)
        {
            var bytes = Encoding.UTF8.GetBytes(value);
            hash.AppendData(Encoding.ASCII.GetBytes(bytes.Length.ToString(CultureInfo.InvariantCulture) + ":"));
            hash.AppendData(bytes);
        }
        Add(question.Length > 0 ? "movevn-policy-v2" : "movevn-policy-v1");
        if (question.Length > 0) Add(question);
        Add(content);
        foreach (var source in sources.OrderBy(s => s.Id).ThenBy(s => s.Version)
            .ThenBy(s => s.Excerpt, StringComparer.Ordinal).ThenBy(s => s.ContentHash ?? "", StringComparer.Ordinal))
        {
            Add(source.Id.ToString(CultureInfo.InvariantCulture));
            Add(source.Version.ToString(CultureInfo.InvariantCulture));
            Add(source.Excerpt); Add(source.ContentHash ?? "");
            Add(source.PolicyKey ?? ""); Add(source.PolicyScope ?? ""); Add(source.ContentType ?? "");
            static string DateField(DateTime? date) => date == null ? "" : DateTime.SpecifyKind(date.Value, DateTimeKind.Utc)
                .ToString("yyyy-MM-dd'T'HH:mm:ss.fff'Z'", CultureInfo.InvariantCulture);
            Add(DateField(source.EffectiveFromUtc)); Add(DateField(source.EffectiveToUtc));
            Add(source.SupersedesPageId?.ToString(CultureInfo.InvariantCulture) ?? "");
        }
        return Convert.ToHexString(hash.GetHashAndReset()).ToLowerInvariant();
    }

    public static bool Matches(string? receipt, string content, IReadOnlyList<AssistantSource> sources, string question = "") =>
        sources.Count > 0 && receipt is { Length: 64 } && receipt == Create(content, sources, question);
}
