using System.Globalization;
using System.Text;
using System.Text.RegularExpressions;
using MoveVN.Application.Common.Errors;
using MoveVN.Application.Common.Exceptions;
using MoveVN.Application.Modules.Chats.DTOs;

namespace MoveVN.Application.Modules.Chats.Services;

public static class ChatMessageRules
{
    public const int MaxImageBytes = 5 * 1024 * 1024;
    public const int MaxImages = 4;
    public static string? ClientKey(string? value)
    {
        if (string.IsNullOrWhiteSpace(value)) return null;
        if (!Guid.TryParse(value, out var key)) throw Invalid("Mã gửi tin nhắn không hợp lệ.");
        return key.ToString("D");
    }
    public static AppException Invalid(string message) => new(ErrorCode.VALIDATION_ERROR, [message]);

    public static void ValidateImage(ChatImageUpload image)
    {
        if (image.Bytes.Length is 0 or > MaxImageBytes) throw Invalid("Mỗi ảnh phải có dung lượng từ 1 byte đến 5 MB.");
        var bytes = image.Bytes.AsSpan();
        var jpeg = bytes.Length >= 4 && bytes[0] == 0xff && bytes[1] == 0xd8 && bytes[2] == 0xff;
        var png = bytes.Length >= 24 && bytes[..8].SequenceEqual(new byte[] { 137, 80, 78, 71, 13, 10, 26, 10 });
        var webp = bytes.Length >= 16 && bytes[..4].SequenceEqual("RIFF"u8) && bytes.Slice(8, 4).SequenceEqual("WEBP"u8);
        if (!(image.ContentType == "image/jpeg" && jpeg || image.ContentType == "image/png" && png || image.ContentType == "image/webp" && webp))
            throw Invalid("Chỉ hỗ trợ ảnh JPG, PNG hoặc WebP đúng định dạng.");
    }
    public static string ImageName(string value)
    {
        var name = Path.GetFileName(value.Replace('\\', '/'));
        name = new string(name.Where(c => !char.IsControl(c)).ToArray());
        return name.Length == 0 ? "anh-chat" : name[..Math.Min(name.Length, 120)];
    }
    public static string SearchPattern(string keyword)
    {
        var normalized = new string(keyword.Normalize(NormalizationForm.FormD).Where(c => CharUnicodeInfo.GetUnicodeCategory(c) != UnicodeCategory.NonSpacingMark).ToArray()).Replace('đ', 'd').Replace('Đ', 'D').ToLowerInvariant();
        normalized = Regex.Replace(normalized.Trim(), @"\s+", " ");
        return string.Concat(normalized.Select(c => c switch
        {
            'a' => "[aàáạảãâầấậẩẫăằắặẳẵ]", 'e' => "[eèéẹẻẽêềếệểễ]", 'i' => "[iìíịỉĩ]",
            'o' => "[oòóọỏõôồốộổỗơờớợởỡ]", 'u' => "[uùúụủũưừứựửữ]", 'y' => "[yỳýỵỷỹ]", 'd' => "[dđ]",
            ' ' => @"\s+", _ => Regex.Escape(c.ToString())
        }));
    }
}
