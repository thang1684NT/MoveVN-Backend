using System.Text.Json;
using System.Text.Json.Nodes;
using System.Text.RegularExpressions;

namespace MoveVN.Application.Common.Security;

// OCR remains available to authorized reviewers, but storage identifiers never leave the API.
public static class DocumentResponseRedactor
{
    public static string? Text(string? value)
    {
        if (value is null) return null;
        value = Regex.Replace(value, @"https?://res\.cloudinary\.com/[^\s\""<>]+", "[document]", RegexOptions.IgnoreCase);
        value = Regex.Replace(value, @"movevn/private/[^\s\""<>]+", "[document]", RegexOptions.IgnoreCase);
        return Regex.Replace(value, @"(?:mvn[12]:|docgcm1:|cldref1:)[^\s]+", "[protected]", RegexOptions.IgnoreCase);
    }

    public static string? Json(string? value)
    {
        if (string.IsNullOrEmpty(value)) return value;
        try
        {
            var node = JsonNode.Parse(value);
            void Walk(JsonNode? current)
            {
                if (current is JsonObject obj)
                    foreach (var property in obj.ToArray())
                    {
                        if (property.Key.Replace("_", "").Contains("publicid", StringComparison.OrdinalIgnoreCase)) obj[property.Key] = null;
                        else if (property.Value is JsonValue v && v.TryGetValue<string>(out var text)) obj[property.Key] = Text(text);
                        else Walk(property.Value);
                    }
                else if (current is JsonArray array)
                    for (var i = 0; i < array.Count; i++)
                        if (array[i] is JsonValue v && v.TryGetValue<string>(out var text)) array[i] = Text(text);
                        else Walk(array[i]);
            }
            Walk(node);
            return node?.ToJsonString();
        }
        catch (JsonException) { return Text(value); }
    }
}
