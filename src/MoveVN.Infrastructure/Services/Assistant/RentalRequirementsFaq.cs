using System.Globalization;
using System.Text;
using System.Text.RegularExpressions;
using MoveVN.Application.Modules.Assistant;

namespace MoveVN.Infrastructure.Services.Assistant;

// Small, curated FAQ backed by BookingService.CreateAsync's verification checks.
// Match only standalone questions; mixed requests still go through the AI/tools.
public static class RentalRequirementsFaq
{
    private static readonly HashSet<string> Questions = new(StringComparer.Ordinal)
    {
        "thue xe can giay to gi", "thue xe can nhung giay to gi",
        "thue xe can mang gi", "thue xe can gi", "can gi de thue xe",
        "dat xe can giay to gi", "dat xe can nhung giay to gi",
        "can giay to gi de thue xe", "can nhung giay to gi de thue xe",
        "thue o to can giay to gi", "thue xe tu lai can giay to gi",
        "thu tuc thue xe", "thu tuc thue xe la gi", "thue xe can thu tuc gi",
        "thue xe co can bang lai khong", "thue xe co can cccd khong",
        "thue xe can bang lai khong", "thue xe can cccd khong"
    };

    public static AssistantAnswer? TryAnswer(string question)
    {
        var decomposed = question.ToLowerInvariant().Replace('đ', 'd').Normalize(NormalizationForm.FormD);
        var plain = new string(decomposed.Where(c => CharUnicodeInfo.GetUnicodeCategory(c) != UnicodeCategory.NonSpacingMark).ToArray());
        var normalized = Regex.Replace(plain, "[^a-z0-9]+", " ").Trim();
        if (!Questions.Contains(normalized)) return null;
        // Do not invent collateral, required originals, fees or vehicle-specific license classes.
        return new("Để đặt thuê xe trên MoveVN, bạn cần xác thực CCCD và giấy phép lái xe trong mục Hồ sơ. Bằng lái phải phù hợp với loại xe và hạng bằng mà xe yêu cầu. Sau khi hồ sơ được xác thực, bạn có thể chọn xe và ngày thuê để đặt xe.", [], [], []);
    }
}
