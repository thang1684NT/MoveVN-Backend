using System.Globalization;
using System.Text.Json;
using MoveVN.Application.Modules.Assistant;

namespace MoveVN.Infrastructure.Services.Assistant;

// The overview action can answer from live catalog facts without another model call.
public static class AssistantVehicleOverview
{
    public static string Name(params string?[] parts)
    {
        var words = new List<string>();
        foreach (var part in parts.Where(part => !string.IsNullOrWhiteSpace(part)))
        {
            var tokens = part!.Split(' ', StringSplitOptions.RemoveEmptyEntries);
            var next = tokens.Where((word, index) => index == 0 || !word.Equals(tokens[index - 1], StringComparison.OrdinalIgnoreCase)).ToArray();
            var overlap = Math.Min(words.Count, next.Length);
            while (overlap > 0 && !words.TakeLast(overlap).SequenceEqual(next.Take(overlap), StringComparer.OrdinalIgnoreCase)) overlap--;
            words.AddRange(next.Skip(overlap));
        }
        return string.Join(" ", words);
    }
    public static bool IsOverview(string text) => AssistantInputPolicy.Fold(text).Trim().TrimEnd('.', '?', '!')
        is "cho toi biet them ve xe nay" or "tell me more about this vehicle" or "tell me more about this car";

    public static string? Render(JsonElement data, string locale)
    {
        if (data.ValueKind != JsonValueKind.Object || !data.TryGetProperty("id", out var id)
            || !id.TryGetInt64(out var value) || value <= 0
            || data.TryGetProperty("lookupStatus", out var status) && status.GetString() == "unavailable") return null;
        var en = locale == "en";
        string? Text(string key) => data.TryGetProperty(key, out var field) && field.ValueKind == JsonValueKind.String
            && !string.IsNullOrWhiteSpace(field.GetString()) ? field.GetString() : null;
        var name = Name(Text("brandName"), Text("modelName"), Text("variantName"));
        var lines = new List<string> { name.Length > 0 ? name : en ? "Vehicle information" : "Thông tin xe" };
        void Add(string key, string vi, string english) { if (Text(key) is { } text) lines.Add($"{(en ? english : vi)}: {text}"); }
        if (data.TryGetProperty("year", out var year) && year.ValueKind == JsonValueKind.Number && year.TryGetInt32(out var y) && y > 0) lines.Add($"{(en ? "Year" : "Năm sản xuất")}: {y}");
        if (data.TryGetProperty("seatCount", out var seats) && seats.ValueKind == JsonValueKind.Number && seats.TryGetInt32(out var count) && count > 0) lines.Add($"{(en ? "Seats" : "Số chỗ")}: {count}");
        Add("transmission", "Hộp số", "Transmission"); Add("fuelType", "Nhiên liệu", "Fuel");
        Add("bodyType", "Kiểu dáng", "Body type"); Add("bikeType", "Loại xe máy", "Motorbike type");
        Add("engineCapacity", "Dung tích động cơ", "Engine capacity"); Add("drivetrain", "Dẫn động", "Drivetrain");
        Add("areaName", "Khu vực", "Area");
        if (data.TryGetProperty("pricePerDay", out var price) && price.TryGetDecimal(out var amount) && amount > 0)
            lines.Add(en ? $"Listed daily price: {amount.ToString("N0", CultureInfo.GetCultureInfo("en-US"))} VND/day. A trip quote depends on your rental dates."
                : $"Giá niêm yết: {amount.ToString("N0", CultureInfo.GetCultureInfo("vi-VN"))} VND/ngày. Giá chuyến thuê được tính theo ngày bạn chọn.");
        if (data.TryGetProperty("features", out var features) && features.ValueKind == JsonValueKind.Array)
        {
            var names = features.EnumerateArray().Where(x => x.ValueKind == JsonValueKind.String).Select(x => x.GetString()).Where(x => !string.IsNullOrWhiteSpace(x)).Take(20).ToList();
            if (names.Count > 0) lines.Add($"{(en ? "Features" : "Tiện nghi")}: {string.Join(", ", names)}");
        }
        lines.Add(en ? "Availability has not been checked. Open the vehicle for its description, or select rental dates to check availability."
            : "Lịch trống chưa được kiểm tra. Bạn có thể xem mô tả trong thông tin xe hoặc chọn ngày thuê để kiểm tra lịch.");
        return string.Join("\n", lines);
    }
}
