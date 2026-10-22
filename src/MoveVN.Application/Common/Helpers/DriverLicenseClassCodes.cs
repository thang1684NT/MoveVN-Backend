using System.Text.RegularExpressions;

namespace MoveVN.Application.Common.Helpers;

/// <summary>
/// Chuẩn hóa hạng GPLX giữa 2 luồng: xác minh (OCR/AI, chuỗi thô như "B2", "b2", "B2,C")
/// và đặt xe (so với RequiredLicenseClass của variant).
/// Quy tắc: tách mã từ chuỗi thô → chuẩn hóa → mở rộng alias cũ/mới (B2 ↔ B2_LEGACY...)
/// rồi mới đối chiếu với master DriverLicenseClasses (không phân biệt hoa/thường).
/// </summary>
public static class DriverLicenseClassCodes
{
    public static string Normalize(string value)
        => value.Trim().ToUpperInvariant().Replace("-", string.Empty).Replace(" ", string.Empty);

    /// <summary>
    /// Tách các mã hạng từ chuỗi OCR thô (vd "B2", "B2,C", "A1_CŨ").
    /// Tách theo từ (giữ nguyên gạch dưới và chữ có dấu) để mã như A1_CŨ
    /// không bị vụn thành "C" rồi nhận nhầm quyền lái xe tải.
    /// </summary>
    public static List<string> Extract(string? licenseClass)
    {
        if (string.IsNullOrWhiteSpace(licenseClass))
        {
            return [];
        }

        return Regex.Split(licenseClass.ToUpperInvariant(), @"[^\p{L}0-9_]+")
            .Select(token => token.Trim())
            .Where(token => token.Length is > 0 and <= 16)
            .Distinct(StringComparer.OrdinalIgnoreCase)
            .ToList();
    }

    /// <summary>
    /// Mở rộng alias giữa hạng hiện hành và hạng cũ (vd B2 ↔ B2_LEGACY)
    /// để bằng lái cũ vẫn được công nhận tương đương.
    /// </summary>
    public static HashSet<string> Expand(IEnumerable<string> licenseClassCodes)
    {
        var result = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        foreach (var code in licenseClassCodes.Select(Normalize).Where(code => !string.IsNullOrWhiteSpace(code)))
        {
            result.Add(code);

            switch (code)
            {
                case "A":
                    // A mới lái được mọi xe của hạng A1.
                    result.Add("A1");
                    result.Add("A1_LEGACY");
                    break;
                case "A2":
                    // A2 cũ (mô tô >175cm3) lái được mọi mô tô.
                    result.Add("A2_LEGACY");
                    result.Add("A");
                    result.Add("A1");
                    result.Add("A1_LEGACY");
                    break;
                case "A1_CŨ":
                    // A1 giấy cũ (đến 175cm3) bao toàn bộ phạm vi A1 mới.
                    result.Add("A1");
                    result.Add("A1_LEGACY");
                    break;
                case "A1":
                    result.Add("A1_LEGACY");
                    break;
                case "A3":
                    result.Add("A3_LEGACY");
                    break;
                case "A4":
                    result.Add("A4_LEGACY");
                    break;
                case "B1":
                    result.Add("B1_LEGACY");
                    result.Add("B1_AUTO_LEGACY");
                    break;
                case "B2":
                    result.Add("B2_LEGACY");
                    break;
                case "B":
                    // B mới tương đương B1/B2 cũ (ô tô đến 9 chỗ).
                    result.Add("B1_LEGACY");
                    result.Add("B1_AUTO_LEGACY");
                    result.Add("B2_LEGACY");
                    break;
                case "C":
                    result.Add("C_LEGACY");
                    break;
                case "D":
                    result.Add("D_LEGACY");
                    break;
                case "E":
                    result.Add("E_LEGACY");
                    break;
                case "FB2":
                    result.Add("FB2_LEGACY");
                    break;
                case "FC":
                    result.Add("FC_LEGACY");
                    break;
                case "FD":
                    result.Add("FD_LEGACY");
                    break;
                case "FE":
                    result.Add("FE_LEGACY");
                    break;
            }
        }

        return result;
    }
}
