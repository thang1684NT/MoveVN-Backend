using MoveVN.Domain.Entities;

namespace MoveVN.Application.Modules.Promotions.Services;

/// <summary>
/// Shared status/window/quota rule for a promotion code.
///
/// Both the customer preview (<c>PromotionService.ValidateAndCalculateAsync</c>)
/// and booking creation (<c>BookingService.CreateAsync</c>) MUST use this so:
///   * a code shown as usable in the UI is never rejected at checkout, and
///   * a code the owner has not approved can never be spent at checkout.
///
/// This matters because OWNER/SHARED promotions are created as
/// <c>ApprovalStatus = "Pending"</c>: without this guard the customer could spend
/// an owner-funded discount the owner never approved, and the owner would pay it.
///
/// Only checks that need no persistence live here. Quota *consumption*
/// (<c>TryConsumeUsageAsync</c>), the per-customer cap, the sponsor budget gate
/// and voucher-claim availability stay in the calling services because they need
/// the database/transaction.
/// </summary>
public static class PromotionEligibility
{
    /// <summary>
    /// Returns a customer-facing failure reason, or <c>null</c> when the code may
    /// be used. <paramref name="now"/> is compared as an instant (UTC), matching
    /// the availability queries used by booking creation and the active-promotion
    /// listing.
    /// </summary>
    public static string? Check(Promotion promo, DateTime now)
    {
        if (!promo.IsActive)
            return "Mã khuyến mãi đã bị vô hiệu hóa.";
        if (promo.ApprovalStatus == "Pending")
            return "Mã khuyến mãi đang chờ chủ xe duyệt.";
        if (promo.ApprovalStatus == "Rejected")
            return "Mã khuyến mãi đã bị chủ xe từ chối.";
        if (promo.StartAt > now)
            return "Mã khuyến mãi chưa đến hạn sử dụng.";
        if (promo.EndAt.HasValue && promo.EndAt.Value < now)
            return "Mã khuyến mãi đã hết hạn.";
        if (promo.UsageCount >= promo.MaxUsageCount)
            return "Mã khuyến mãi đã hết lượt sử dụng.";
        return null;
    }
}
