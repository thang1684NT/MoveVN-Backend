using System.Globalization;
using System.Text.Json;
using System.Text.RegularExpressions;
using MoveVN.Application.Modules.Assistant;

namespace MoveVN.Infrastructure.Services.Assistant;

/// <summary>Customer budgets and applied filters never authorize quoted vehicle prices.</summary>
public static class AssistantPriceGuard
{
    public static bool Unsupported(string content, IReadOnlyList<AssistantToolResult> facts)
    {
        var relevant = facts.Where(fact => fact.Name is "vehicles.search" or "vehicles.detail" or "pricing.quote").ToList();
        if (relevant.Count == 0) return false;
        var daily = new HashSet<decimal>(); var totals = new HashSet<decimal>();
        foreach (var fact in relevant)
        {
            if (fact.Data.ValueKind != JsonValueKind.Object || AssistantEvidenceGuard.LookupUnavailable(fact)) continue;
            if (fact.Name == "pricing.quote")
            {
                Add(fact.Data, "total", totals);
                if (fact.Data.TryGetProperty("quote", out var quote)) Add(quote, "total", totals);
            }
            else
            {
                AddVehicle(fact.Data);
                if (fact.Data.TryGetProperty("items", out var items) && items.ValueKind == JsonValueKind.Array)
                    foreach (var item in items.EnumerateArray()) AddVehicle(item);
            }
        }
        foreach (var original in AssistantPolicySentences.Split(content).SelectMany(sentence => Regex.Split(sentence, @";|\b(?:but|however|nhung|tuy nhien)\b", RegexOptions.IgnoreCase)))
        {
            var sentence = AssistantInputPolicy.Fold(original);
            if (!Regex.IsMatch(sentence, @"\b(?:price|daily rate|rental total|rental costs?|costs?|gia|tong tien thue)\b|per day|/day|/ngay|moi ngay")) continue;
            if (AssistantLanguage.HasForeignCurrency(sentence)) return true;
            var values = Regex.Matches(sentence, @"(?<![\w/])(\d+(?:[.,]\d+)*)\s*(k|trieu|million|vnd|dong|d|₫)(?=$|[\s.,;!?/])");
            foreach (Match match in values)
            {
                var prefix = sentence[..match.Index];
                var budget = Regex.Match(prefix, @"\b(?:budget|ngan sach)\b[^;.!?]{0,60}$");
                if (budget.Success && !Regex.IsMatch(budget.Value, @"\b(?:price|rate|costs?|gia|rent for)\b")) continue;
                var numeric = match.Groups[1].Value;
                if (Regex.IsMatch(numeric, @"^\d{1,3}(?:[.,]\d{3})+$")) numeric = numeric.Replace(",", "").Replace(".", "");
                else numeric = numeric.Replace(',', '.');
                if (!decimal.TryParse(numeric, NumberStyles.AllowDecimalPoint, CultureInfo.InvariantCulture, out var amount)) return true;
                var multiplier = match.Groups[2].Value is "k" ? 1000 : match.Groups[2].Value is "trieu" or "million" ? 1000000 : 1;
                if (amount > decimal.MaxValue / multiplier) return true;
                amount *= multiplier;
                var perDay = Regex.IsMatch(sentence, @"per day|/day|/ngay|moi ngay|daily rate");
                if (!(perDay ? daily.Contains(amount) : daily.Contains(amount) || totals.Contains(amount))) return true;
            }
        }
        return false;
        void AddVehicle(JsonElement item) { Add(item, "pricePerDay", daily); Add(item, "totalDynamicPrice", totals); }
        static void Add(JsonElement item, string name, HashSet<decimal> values)
        {
            if (item.ValueKind == JsonValueKind.Object && item.TryGetProperty(name, out var amount) && amount.ValueKind == JsonValueKind.Number && amount.TryGetDecimal(out var number)) values.Add(number);
        }
    }
}
