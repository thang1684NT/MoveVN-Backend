using System.Globalization;

namespace MoveVN.Application.Modules.Contracts.DTOs;

public static class ContractSurchargeText
{
    public const string MissingLateReturnPolicy = "Hợp đồng chưa ghi nhận chính sách phí trả xe trễ; chưa có căn cứ tính tự động khoản phí này từ hợp đồng.";

    public static bool IsLateReturn(ContractSurchargeTerm term) =>
        string.Equals(term.FeeType, "LateReturn", StringComparison.OrdinalIgnoreCase)
        || string.Equals(term.FeeType, "Overtime", StringComparison.OrdinalIgnoreCase);

    public static string Describe(ContractSurchargeTerm term)
    {
        if (!IsLateReturn(term))
            return !string.IsNullOrWhiteSpace(term.Description) ? term.Description
                : $"{Money(term.UnitPrice)}{(term.CalculationMethod == "PerHour" ? "/giờ" : term.CalculationMethod == "PerKm" ? "/km" : string.Empty)}";

        var grace = term.LateGraceHours ?? 0m;
        var parts = new List<string>
        {
            "Thời gian trễ tính từ giờ trả xe đến thời điểm trả xe thực tế được ghi nhận trên hệ thống.",
            $"Miễn phí trong {Number(grace)} giờ đầu; chỉ tính phí khi thời gian trễ vượt thời gian miễn phí."
        };
        if (string.Equals(term.CalculationMethod, "PerHour", StringComparison.OrdinalIgnoreCase) && term.UnitPrice > 0m)
            parts.Add($"Phí theo giờ: {Money(term.UnitPrice)}/giờ × số giờ trễ sau khi trừ {Number(grace)} giờ miễn phí (số giờ làm tròn đến 2 chữ số thập phân).");
        else
            parts.Add($"Phí theo ngày: {Money(term.UnitPrice)}/ngày × số ngày của phần thời gian trễ sau khi trừ giờ miễn phí; mỗi 24 giờ tính 01 ngày, phần lẻ làm tròn lên 01 ngày.");

        if (term.LateDailyRate.HasValue && term.LateDayThresholdHours is > 0m)
            parts.Add($"Khi tổng thời gian trễ vượt {Number(term.LateDayThresholdHours.Value)} giờ và đã hết thời gian miễn phí: chuyển sang {Money(term.LateDailyRate.Value)}/ngày × số ngày trễ (tổng số giờ trễ / 24, làm tròn lên); không cộng thêm phí theo giờ.");

        parts.Add(term.MaxAmount.HasValue ? $"Tổng phí trả trễ tối đa: {Money(term.MaxAmount.Value)}." : "Không quy định mức trần phí trả trễ.");
        if (!string.IsNullOrWhiteSpace(term.Description)) parts.Add($"Ghi chú: {term.Description}");
        return string.Join(" ", parts);
    }

    private static string Number(decimal value) => value.ToString("0.##", CultureInfo.GetCultureInfo("vi-VN"));
    private static string Money(decimal value) => value.ToString("N0", CultureInfo.GetCultureInfo("vi-VN")) + " VNĐ";
}
