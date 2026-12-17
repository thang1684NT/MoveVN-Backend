using System.Text.Json;
using System.Text.RegularExpressions;

namespace MoveVN.Infrastructure.Services.Assistant;

/// <summary>Fast catalog copy uses applied constraints, never model prose or assumed specifications.</summary>
public static class AssistantCatalogCopy
{
    public static string Matches(JsonElement data, string locale)
    {
        var en = locale == "en";
        var exactModel = false;
        var parts = new List<string>();
        if (data.TryGetProperty("appliedFilters", out var filters) && filters.ValueKind == JsonValueKind.Object)
        {
            string? Read(string name) => filters.TryGetProperty(name, out var value)
                && value.ValueKind is JsonValueKind.String or JsonValueKind.Number ? value.ToString() : null;
            exactModel = filters.TryGetProperty("modelId", out var model) && model.ValueKind == JsonValueKind.Number
                && model.TryGetInt32(out var modelId) && modelId > 0;
            var seats = Read("seatCount");
            if (seats != null && Regex.IsMatch(seats, @"^(?:>=)?[1-9][0-9]?$") && int.Parse(seats.Replace(">=", "")) <= 50)
                parts.Add(seats.StartsWith(">=")
                    ? en ? $"at least {seats[2..]} seats" : $"ít nhất {seats[2..]} chỗ"
                    : en ? $"{seats} seats" : $"{seats} chỗ");
            var fuel = Read("fuelTypes") ?? Read("fuelType");
            var fuels = (fuel ?? "").Split(',').Select(value => value.Trim()).Distinct().ToArray();
            var translated = fuels.Select(value => value switch
            {
                "Gasoline" => en ? "petrol" : "xăng", "Diesel" => en ? "diesel" : "dầu",
                "Electric" => en ? "electric" : "điện", "Hybrid" => "hybrid",
                "Plug-in Hybrid" => en ? "plug-in hybrid" : "hybrid sạc điện", _ => null
            }).ToArray();
            if (translated.Length > 0 && translated.All(value => value != null))
                parts.Add((en ? "" : "chạy ") + string.Join(en ? " or " : " hoặc ", translated));
            var transmission = Read("transmissions") ?? Read("transmission");
            var gearbox = transmission switch
            {
                "Automatic" or "Automatic,CVT,DCT" => en ? "automatic" : "số tự động",
                "Manual" => en ? "manual" : "số sàn", "CVT" => "CVT", "DCT" => "DCT", _ => null
            };
            if (gearbox != null) parts.Add(gearbox);
            var body = Read("bodyTypes") ?? Read("bodyType");
            if (parts.Count < 3 && body is "SUV" or "Sedan" or "Hatchback" or "Coupe" or "Convertible" or "Wagon" or "Pickup" or "MPV/Minivan")
                parts.Add(body);
        }
        var description = parts.Count == 0 ? "" : " (" + string.Join(", ", parts.Take(3)) + ")";
        var intro = exactModel
            ? en ? "I found the model you asked about" : "Mình tìm thấy đúng dòng xe bạn hỏi"
            : en ? "Here are some vehicles to consider" : "Mình tìm được xe để bạn tham khảo và so sánh";
        return intro + description + (en
            ? ". Choose Quick booking to review the rental details for a vehicle."
            : ". Bạn có thể bấm Đặt xe nhanh để xem chi tiết thuê từng xe.");
    }
}
