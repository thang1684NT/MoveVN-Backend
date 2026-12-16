using System.Text.RegularExpressions;
using System.Text.Json;
using MoveVN.Application.Modules.Assistant;

namespace MoveVN.Infrastructure.Services.Assistant;

/// <summary>Answers a vehicle class question from the catalog field used by booking checks.</summary>
public static class AssistantVehicleLicense
{
    public static async Task<AssistantAnswer?> TryAnswerAsync(ConversationState state, string content,
        IAssistantTools tools, long userId, string locale, CancellationToken ct)
    {
        var vehicleId = state.SelectedVehicle?.Id ?? state.FocusVehicleId;
        if (vehicleId is not > 0 || !IsQuestion(content)) return null;
        var detail = await tools.ExecuteAsync(userId,
            new("vehicles.detail", JsonSerializer.SerializeToElement(new { id = vehicleId.Value })), ct);
        return Render(detail, locale);
    }

    public static bool IsQuestion(string content)
    {
        var text = AssistantInputPolicy.Fold(AssistantInputPolicy.Normalize(content));
        if (text.Length > 300) return false;
        bool Has(string pattern) => Regex.IsMatch(text, pattern, RegexOptions.None, TimeSpan.FromMilliseconds(100));
        // Mixed requests and personal/foreign licence eligibility still need the full policy flow.
        return Has(@"\b(?:gplx|giay phep lai xe|bang(?: lai)?|hang bang|bang hang|licen[cs]e)\b")
            && (Has(@"\b(?:hang|class|category)\b")
                || Has(@"\b(?:can|yeu cau)\s+(?:gplx|giay phep lai xe|bang(?: lai)?)\s+(?:gi|nao)\b"))
            && Has(@"\b(?:gi|nao|can|yeu cau|what|which|required|need)\b")
            && (Has(@"\b(?:xe nay|xe dang chon|chiec nay|this car|this vehicle|it)\b")
                || Has(@"^(?:can\s+)?(?:gplx|bang lai|giay phep lai xe)\s+(?:can\s+)?hang\s+(?:gi|nao)[?.! ]*$"))
            && !Has(@"\b(?:va|and|nuoc ngoai|quoc te|foreign|international|idp|passport|het han|expired|cua toi|my licen[cs]e|toi co|i have|khong can|giao xe|delivery|gia|phi|coc|deposit|hoan tien|refund)\b|\d");
    }

    public static AssistantAnswer? Render(AssistantToolResult detail, string locale)
    {
        var data = detail.Data;
        if (detail.Name != "vehicles.detail" || data.ValueKind != JsonValueKind.Object
            || !data.TryGetProperty("id", out var id) || id.ValueKind != JsonValueKind.Number
            || !id.TryGetInt64(out var vehicleId) || vehicleId <= 0
            || AssistantEvidenceGuard.LookupUnavailable(detail)) return null;
        string? Text(string key) => data.TryGetProperty(key, out var field) && field.ValueKind == JsonValueKind.String
            && !string.IsNullOrWhiteSpace(field.GetString()) ? field.GetString()!.Trim() : null;
        var name = AssistantVehicleOverview.Name(Text("brandName"), Text("modelName"), Text("variantName"));
        var code = Text("requiredLicenseClassCode");
        var en = locale == "en";
        var vehicle = name.Length > 0 ? name : en ? "this vehicle" : "xe này";
        var content = code != null
            ? en ? $"The required driving licence class configured for {vehicle} is {code}. Licence compatibility is checked when you book."
                : $"Theo dữ liệu của {vehicle}, hạng GPLX yêu cầu là {code}. Hệ thống kiểm tra bằng lái tương thích khi bạn đặt xe."
            : en ? $"The catalog does not specify a required driving licence class for {vehicle}. Please ask MoveVN support to confirm the requirement before booking."
                : $"Dữ liệu của {vehicle} chưa có hạng GPLX yêu cầu. Bạn cần nhờ nhân viên MoveVN xác nhận điều kiện bằng lái trước khi đặt xe.";
        return new(content, [], [detail], []) { Outcome = code == null ? "clarification" : "answered",
            ReasonCode = code == null ? "VEHICLE_LICENSE_UNSPECIFIED" : "VEHICLE_LICENSE_REQUIRED",
            PolicyVerified = true, BusinessEvidence = [detail] };
    }
}
