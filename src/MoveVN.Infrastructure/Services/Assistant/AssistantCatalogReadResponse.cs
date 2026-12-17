using System.Text.Json;
using System.Text.RegularExpressions;
using MoveVN.Application.Modules.Assistant;

namespace MoveVN.Infrastructure.Services.Assistant;

/// <summary>Render an already understood catalog read from its live result, without another model round trip.</summary>
public static class AssistantCatalogReadResponse
{
    public static bool IsSearchOnly(string latest)
    {
        // SEARCH_CARS is a primary action and can coexist with another request.
        // Keep planning for those requests even when the model reports high confidence.
        var text = AssistantInputPolicy.Fold(latest);
        return !AssistantEvidenceGuard.NeedsVerification(latest)
            && !Regex.IsMatch(text, @"\b(?:chinh sach|dieu kien|quy dinh|thu tuc|giay to|bang lai|dat coc|tien coc|thanh toan|bao hiem|giao xe|dat xe|dat giup|don thue|don cua toi|don hang|thong so|can gi|can chuan bi|huy|hoan tien|khuyen mai|giam gia|ma giam|so sanh|danh gia|policy|policies|terms|conditions|insurance|delivery|payments?|booking|book|reserve|reservation|cancel|refund|discount|promotions?|coupons?|compare|comparison|reviews?|specifications?|details?|what do i need|what is needed)\b",
                RegexOptions.None, TimeSpan.FromMilliseconds(100));
    }

    public static string? Content(ToolEnvelope result, string locale)
    {
        var en = locale == "en";
        if (!result.Ok)
            return en ? "The catalog lookup was interrupted, so I cannot confirm the result. Would you like to retry or ask staff for help?"
                : "Phần tra cứu đang bị gián đoạn nên mình chưa thể kết luận kết quả. Bạn muốn thử lại hay gặp nhân viên hỗ trợ?";
        return Content(result.Data, locale, result.Relaxations.Count > 0);
    }

    internal static string? Content(JsonElement data, string locale, bool relaxed)
    {
        var en = locale == "en";
        if (data.ValueKind != JsonValueKind.Object || !data.TryGetProperty("items", out var items) || items.ValueKind != JsonValueKind.Array
            || !data.TryGetProperty("lookupStatus", out var status) || status.ValueKind != JsonValueKind.String || status.GetString() is not ("success" or "empty")
            || !data.TryGetProperty("availabilityChecked", out var availability) || availability.ValueKind is not (JsonValueKind.True or JsonValueKind.False)) return null;
        if (items.GetArrayLength() == 0)
            return availability.GetBoolean()
                ? en ? "I haven't found cars matching the rental dates and selected filters. This does not mean every car is booked. Would you like to adjust the dates or search filters?"
                    : "Mình chưa tìm thấy xe khớp đồng thời lịch thuê và các bộ lọc đã chọn. Kết quả này không có nghĩa tất cả xe đều bận. Bạn muốn điều chỉnh lịch thuê hoặc bộ lọc tìm xe không?"
                : en ? "I haven't found cars matching these filters in the current catalog. Rental availability has not been checked. Would you like to adjust the search filters?"
                    : "Mình chưa tìm thấy xe khớp bộ lọc này trong danh sách hiện tại; lịch trống chưa được kiểm tra. Bạn muốn điều chỉnh bộ lọc tìm xe không?";
        if (relaxed)
            return en ? "Here are some alternatives after broadening the search conditions. Take a look at the cars below."
                : "Mình tìm được một số phương án sau khi mở rộng điều kiện tìm kiếm. Bạn xem các xe bên dưới nhé.";
        // Keep details and numeric facts in the trusted cards. This copy does not
        // infer specifications, availability or a total trip price from a preference.
        return AssistantCatalogCopy.Matches(data, locale);
    }
}
