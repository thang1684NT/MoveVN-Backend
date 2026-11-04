using Microsoft.AspNetCore.Http;

namespace MoveVN.Api.Extensions;

/// <summary>
/// Resolve effective UI language: ?lang query string wins, then Accept-Language header.
/// Anything not mapping to en/vi returns null (callers treat null as default "vi").
/// </summary>
public static class LangResolver
{
    public static string? Resolve(HttpRequest request, string? langQuery)
    {
        if (!string.IsNullOrWhiteSpace(langQuery))
            return langQuery.Trim();

        var header = request.Headers.AcceptLanguage.ToString();
        if (string.IsNullOrWhiteSpace(header))
            return null;

        // Use the first comma-separated token (drop q-values): "en-US,en;q=0.9" -> "en-US".
        var raw = header.Split(',', StringSplitOptions.RemoveEmptyEntries)[0].Trim();
        return raw.Length == 0 ? null : raw;
    }
}
