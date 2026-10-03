using System.Globalization;
using System.Text.Json;
using System.Text.RegularExpressions;
using MoveVN.Application.Modules.Assistant;

namespace MoveVN.Infrastructure.Services.Assistant;

public static partial class GroundingRenderer
{
    [GeneratedRegex(@"\{\{([^{}]+)\}\}")]
    private static partial Regex Placeholders();
    [GeneratedRegex(@"\d|https?://|www\.|<[^>]+>", RegexOptions.IgnoreCase)]
    private static partial Regex Ungrounded();
    public static Dictionary<string, string> Facts(IEnumerable<AgentScratch> scratch)
    {
        var facts = new Dictionary<string, string>(StringComparer.Ordinal);
        foreach (var entry in scratch.Where(x => x.Result.Ok))
        {
            var data = entry.Result.Data;
            var prefix = entry.Tool.StartsWith("vehicles.", StringComparison.Ordinal) ? "vehicle"
                : entry.Tool.StartsWith("bookings.", StringComparison.Ordinal) ? "booking" : "result:" + entry.CallId;
            AddObject(facts, "result:" + entry.CallId, data);
            if (data.TryGetProperty("id", out var id)) AddObject(facts, prefix + ":" + id, data);
            if (data.TryGetProperty("items", out var items) && items.ValueKind == JsonValueKind.Array)
                foreach (var item in items.EnumerateArray())
                    if (item.TryGetProperty("id", out var itemId)) AddObject(facts, prefix + ":" + itemId, item);
            if (entry.Tool == "pricing.quote" || entry.Tool == "promotions.validate") AddObject(facts, "quote", data);
            if (data.TryGetProperty("quote", out var quote) && quote.ValueKind == JsonValueKind.Object) AddObject(facts, "quote", quote);
            if (data.TryGetProperty("slots", out var slots)) AddObject(facts, "draft", slots);
        }
        return facts;
    }
    private static void AddObject(Dictionary<string, string> facts, string prefix, JsonElement value, int depth = 0)
    {
        if (value.ValueKind != JsonValueKind.Object || depth > 2) return;
        foreach (var prop in value.EnumerateObject())
        {
            if (prop.Name is "confirmToken" or "quoteId" or "checkoutUrl" or "qrCode" or "description" or "comment" or "excerpt"
                or "pickupAddress" or "returnAddress" or "customerNote" or "sources") continue;
            var key = prefix + "." + prop.Name;
            if (prop.Value.ValueKind == JsonValueKind.Object) { AddObject(facts, key, prop.Value, depth + 1); continue; }
            if (prop.Value.ValueKind is JsonValueKind.Array or JsonValueKind.Null or JsonValueKind.Undefined) continue;
            var text = prop.Value.ToString();
            if (text.Length > 200 || text.Contains("http", StringComparison.OrdinalIgnoreCase) || text.Contains('<')) continue;
            if (prop.Value.ValueKind == JsonValueKind.Number && prop.Value.TryGetDecimal(out var money)
                && Regex.IsMatch(prop.Name, "price|total|amount|deposit|discount|rental|fee", RegexOptions.IgnoreCase)
                && !Regex.IsMatch(prop.Name, "days|percent|count", RegexOptions.IgnoreCase))
                text = money.ToString("N0", CultureInfo.GetCultureInfo("vi-VN")) + " ₫";
            facts[key] = text;
        }
    }
    public static (string Content, bool Rejected) Render(string content, IReadOnlyDictionary<string, string> facts)
    {
        var rejected = false;
        // Validate literal segments BEFORE substitution so copied digits cannot masquerade as grounded text.
        var sentences = Regex.Split(content, @"(?<=[.!?\n])\s+(?=[^{}]*(?:\{|$))");
        var valid = new List<string>();
        foreach (var sentence in sentences)
        {
            var unknown = Placeholders().Matches(sentence).Any(x => !facts.ContainsKey(x.Groups[1].Value));
            var literals = Placeholders().Replace(sentence, "");
            if (unknown || literals.Contains("{{") || literals.Contains("}}") || Ungrounded().IsMatch(literals)) { rejected = true; continue; }
            valid.Add(Placeholders().Replace(sentence, match => facts[match.Groups[1].Value]));
        }
        var output = string.Join(" ", valid).Trim();
        return (output.Length == 0 ? "Bạn xem thông tin đã xác thực ở thẻ bên dưới nhé. Nếu chưa đủ thông tin, mình có thể hỗ trợ tra cứu tiếp." : output, rejected);
    }
}
