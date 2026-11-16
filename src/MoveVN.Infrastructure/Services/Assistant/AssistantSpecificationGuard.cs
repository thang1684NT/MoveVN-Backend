using System.Globalization;
using System.Text.Json;
using System.Text.RegularExpressions;
using MoveVN.Application.Modules.Assistant;

namespace MoveVN.Infrastructure.Services.Assistant;

/// <summary>Checks measured specifications against this turn's catalog facts.
/// Semantic attribution and nonnumeric claims still require the model contract.</summary>
public static class AssistantSpecificationGuard
{
    private static readonly Regex Measures = new(@"(?<![\w/])(\d+(?:[.,]\d+)?)\s*(?:[-–—‑]\s*(\d+(?:[.,]\d+)?))?\s*[-‑]?\s*(km/h|kwh|km|kw|hp|ma luc|cho|do|seats?|seaters?|degrees?)\b",
        RegexOptions.Compiled, TimeSpan.FromMilliseconds(100));

    public static bool Unsupported(string content, IReadOnlyList<AssistantToolResult> facts)
    {
        var claims = Read(content);
        if (claims.Count == 0) return false;
        var evidence = new HashSet<(decimal, string)>();
        var hasVehicle = false;
        foreach (var fact in facts.Where(x => x.Name is "vehicles.search" or "vehicles.detail")) Collect(fact.Data);
        return hasVehicle && claims.Any(claim => !evidence.Contains(claim));

        void Collect(JsonElement value)
        {
            if (value.ValueKind != JsonValueKind.Object) return;
            if (value.TryGetProperty("id", out var id) && id.ValueKind == JsonValueKind.Number && id.TryGetInt64(out var number) && number > 0) hasVehicle = true;
            if (value.TryGetProperty("seatCount", out var seats) && seats.ValueKind == JsonValueKind.Number && seats.TryGetDecimal(out var count)) evidence.Add((count, "cho"));
            foreach (var field in new[] { "description", "features", "specifications" })
                if (value.TryGetProperty(field, out var spec))
                    foreach (var text in spec.ValueKind == JsonValueKind.Array ? spec.EnumerateArray().ToArray() : new[] { spec })
                        if (text.ValueKind == JsonValueKind.String)
                        {
                            var source = text.GetString()!;
                            evidence.UnionWith(Read(source));
                            if (Regex.IsMatch(AssistantInputPolicy.Fold(source), @"\bcamera\s+360\b", RegexOptions.None, TimeSpan.FromMilliseconds(100))) evidence.Add((360, "do"));
                        }
            if (value.TryGetProperty("items", out var items) && items.ValueKind == JsonValueKind.Array)
                foreach (var item in items.EnumerateArray()) Collect(item);
        }
    }

    private static HashSet<(decimal, string)> Read(string content)
    {
        var values = new HashSet<(decimal, string)>();
        foreach (Match match in Measures.Matches(AssistantInputPolicy.Fold(content)))
            foreach (var group in new[] { match.Groups[1], match.Groups[2] })
                if (group.Success && decimal.TryParse(group.Value.Replace(',', '.'), NumberStyles.AllowDecimalPoint, CultureInfo.InvariantCulture, out var number))
                    values.Add((number, match.Groups[3].Value.StartsWith("seat", StringComparison.Ordinal) ? "cho"
                        : match.Groups[3].Value.StartsWith("degree", StringComparison.Ordinal) ? "do" : match.Groups[3].Value));
        return values;
    }
}
