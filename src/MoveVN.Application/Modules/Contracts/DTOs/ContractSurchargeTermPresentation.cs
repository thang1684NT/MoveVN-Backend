using System.Globalization;

namespace MoveVN.Application.Modules.Contracts.DTOs;

public static class ContractSurchargeTermPresentation
{
    private static readonly CultureInfo Vietnamese = CultureInfo.GetCultureInfo("vi-VN");

    public static string Describe(ContractSurchargeTerm term)
    {
        if (!string.Equals(term.FeeType, "LateReturn", StringComparison.OrdinalIgnoreCase))
            return !string.IsNullOrWhiteSpace(term.Description) ? term.Description :
                $"{Money(term.UnitPrice)}{(term.CalculationMethod == "PerHour" ? "/giờ" : term.CalculationMethod == "PerKm" ? "/km" : string.Empty)}{(term.LateDayThresholdHours.HasValue ? $"; nếu vượt {term.LateDayThresholdHours} giờ thì tính thêm 01 ngày thuê theo chính sách" : string.Empty)}";

        var parts = new List<string>
        {
            term.PolicySource switch
            {
                "Owner" => "Áp dụng mức phí do chủ xe quy định, đã chốt khi đặt xe.",
                "System" => "Áp dụng mức phí mặc định của MoveVN, đã chốt khi đặt xe.",
                _ => "Áp dụng điều khoản trả trễ đã lưu trong hợp đồng."
            }
        };
        var grace = term.LateGraceHours ?? 0m;
        parts.Add(grace > 0 ? $"Miễn phí {Hours(grace)} giờ trả trễ đầu tiên." : "Không có thời gian miễn phí trả trễ.");
        parts.Add(string.Equals(term.CalculationMethod, "PerHour", StringComparison.OrdinalIgnoreCase) && term.UnitPrice > 0m
            ? $"Sau thời gian miễn trễ: {Money(term.UnitPrice)}/giờ; số giờ tính phí làm tròn đến 2 chữ số thập phân."
            : $"Sau thời gian miễn trễ: {Money(term.UnitPrice)}/ngày (24 giờ); phần ngày lẻ làm tròn lên.");

        if (term.LateDailyRate.HasValue && term.LateDayThresholdHours is > 0m)
            parts.Add($"Trả trễ vượt {Hours(term.LateDayThresholdHours.Value)} giờ và vượt giờ miễn trễ: thay phí giờ bằng {Money(term.LateDailyRate.Value)}/ngày trên toàn bộ thời gian trả trễ, không trừ giờ miễn; mỗi 24 giờ là 1 ngày, phần ngày lẻ làm tròn lên.");
        parts.Add(term.MaxAmount.HasValue ? $"Tổng phí trả trễ tối đa: {Money(term.MaxAmount.Value)}." : "Điều khoản không quy định mức phí tối đa.");
        if (!string.IsNullOrWhiteSpace(term.Description))
            parts.Add($"Ghi chú đã lưu: {term.Description.Trim()}");
        return string.Join(" ", parts);
    }

    private static string Money(decimal value) => value.ToString("N0", Vietnamese) + " VNĐ";
    private static string Hours(decimal value) => value.ToString("0.##", Vietnamese);
}
