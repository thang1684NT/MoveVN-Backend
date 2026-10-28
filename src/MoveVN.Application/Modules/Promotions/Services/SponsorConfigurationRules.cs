using MoveVN.Application.Modules.SystemConfigs.DTOs;
using MoveVN.Application.Modules.SystemConfigs.Interfaces;

namespace MoveVN.Application.Modules.Promotions.Services;

/// <summary>
/// Single fail-closed rule for platform sponsor limits. When the SYSTEM/SHARED
/// feature is ON, both the period budget and the per-voucher cap must be strictly
/// positive. Zero, negative or missing values are NOT "unlimited" — they are an
/// invalid configuration that blocks every new sponsor commitment.
/// </summary>
public static class SponsorConfigurationRules
{
    public const string BudgetNotConfigured =
        "Cấu hình tài trợ chưa hợp lệ: ngân sách tài trợ mỗi kỳ (sponsor_budget_total) phải lớn hơn 0. Giá trị 0 không có nghĩa là không giới hạn.";

    public const string PerVoucherNotConfigured =
        "Cấu hình tài trợ chưa hợp lệ: trần tài trợ mỗi lượt voucher (sponsor_max_per_voucher) phải lớn hơn 0. Giá trị 0 không có nghĩa là không giới hạn.";

    public static string? Validate(decimal budgetTotal, decimal perVoucherCap)
    {
        if (budgetTotal <= 0m)
            return BudgetNotConfigured;
        if (perVoucherCap <= 0m)
            return PerVoucherNotConfigured;
        return null;
    }

    public static async Task<string?> ValidateAsync(
        ISystemConfigService systemConfig,
        CancellationToken ct = default)
    {
        var budgetTotal = await systemConfig.GetDecimalAsync(SystemConfigKeys.SponsorBudgetTotal, 0m, ct);
        var perVoucherCap = await systemConfig.GetDecimalAsync(SystemConfigKeys.SponsorMaxPerVoucher, 0m, ct);
        return Validate(budgetTotal, perVoucherCap);
    }
}
