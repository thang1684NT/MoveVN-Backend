using MoveVN.Application.Modules.Promotions.Interfaces;
using MoveVN.Application.Modules.SystemConfigs.DTOs;
using MoveVN.Application.Modules.SystemConfigs.Interfaces;
using MoveVN.Domain.Entities;

namespace MoveVN.Application.Modules.Promotions.Services;

/// <summary>
/// Shared SYSTEM/SHARED sponsorship gate. Used by BOTH booking creation and the
/// preview endpoint so "mã hợp lệ" in the UI cannot turn into a hard failure at
/// checkout (and vice versa).
///
/// Policy: platform-sponsored vouchers require the explicit feature flag, Admin
/// approval, a valid configuration (both limits strictly positive), the
/// per-voucher cap and the remaining period budget. A missing/zero/negative limit
/// fails closed instead of meaning "unlimited". OWNER vouchers never reach this
/// gate (zero platform share).
/// </summary>
public static class SponsorVoucherGate
{
    public static async Task<string?> CheckAsync(
        Promotion promo,
        decimal promoDiscount,
        ISystemConfigService systemConfig,
        ISponsorBudgetRepository? sponsorBudgetRepo,
        ISponsorObligationRepository? sponsorObligationRepo,
        CancellationToken ct = default)
    {
        var enabled = await systemConfig.GetBoolAsync(SystemConfigKeys.SponsorSystemSharedEnabled, false, ct);
        if (!enabled)
            return "Mã khuyến mãi do nền tảng tài trợ (System/Shared) hiện chưa được bật.";

        if (!string.Equals(promo.ApprovalStatus, "Approved", StringComparison.OrdinalIgnoreCase))
            return "Mã khuyến mãi do nền tảng tài trợ cần được Admin phê duyệt trước khi áp dụng.";

        var (_, systemShare) = VoucherSponsorshipCalculator.Split(
            promoDiscount, promo.WhoBears, promo.OwnerBearsPercent);

        var perVoucherCap = await systemConfig.GetDecimalAsync(SystemConfigKeys.SponsorMaxPerVoucher, 0m, ct);
        var budgetTotal = await systemConfig.GetDecimalAsync(SystemConfigKeys.SponsorBudgetTotal, 0m, ct);

        // Fail closed before any budget or quota side effect: zero/negative/missing
        // limits are an invalid configuration, not "unlimited".
        if (SponsorConfigurationRules.Validate(budgetTotal, perVoucherCap) is { } configurationError)
            return configurationError;

        var periodDays = await systemConfig.GetIntAsync(SystemConfigKeys.SponsorBudgetPeriodDays, 30, ct);

        decimal committed = 0m;
        if (sponsorBudgetRepo is not null)
        {
            // Counter is the authoritative committed total and the value the
            // atomic reservation updates, so the pre-check agrees with it.
            committed = await sponsorBudgetRepo.GetCommittedAsync(
                SponsorBudgetGate.PeriodKey(DateTime.UtcNow, periodDays), ct);
        }
        else if (sponsorObligationRepo is not null)
        {
            committed = await sponsorObligationRepo.GetCommittedTotalSinceAsync(
                SponsorBudgetGate.PeriodStart(DateTime.UtcNow, periodDays), ct);
        }

        var decision = SponsorBudgetGate.Evaluate(systemShare, committed, budgetTotal, perVoucherCap);
        return decision.Outcome == SponsorBudgetOutcome.Allowed ? null : decision.Reason;
    }
}
