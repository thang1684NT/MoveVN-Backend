using System.Text.Json;

namespace MoveVN.Infrastructure.Services;

internal static class AuditHistoryValues
{
    public static string? Read(string? value, string field)
    {
        if (string.IsNullOrWhiteSpace(value) || value == "null") return null;
        try
        {
            using var doc = JsonDocument.Parse(value);
            if (doc.RootElement.ValueKind == JsonValueKind.Object)
                foreach (var p in doc.RootElement.EnumerateObject())
                    if (p.Name.Equals(field, StringComparison.OrdinalIgnoreCase)) return p.Value.ValueKind == JsonValueKind.Null ? null : p.Value.ToString();
            if (field == "Status" && doc.RootElement.ValueKind == JsonValueKind.String) return doc.RootElement.GetString();
            return null;
        }
        catch (JsonException) { return field == "Status" ? value : null; }
    }
}
