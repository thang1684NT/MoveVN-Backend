using MoveVN.Domain.Entities;

namespace MoveVN.Application.Modules.Promotions.Services;

/// <summary>
/// Single shared eligibility rule for a promotion code. Preview, active-promotion
/// listing and booking checkout MUST all call this so the UI can never advertise a
/// code that checkout will reject.
///
/// Owner scope is independent of <see cref="Promotion.WhoBears"/>:
/// a promotion with <c>OwnerId = A</c> may only be used on vehicles owned by A,
/// whether A (or MoveVN) bears the cost.
///
/// A promotion with <c>OwnerId = null</c> and <c>WhoBears</c> Owner/Shared is an
/// Admin-published global campaign. It only becomes usable for an owner's vehicles
/// after that owner has explicitly opted in (<c>Accepted</c>). This is checked here
/// when the caller supplies the participation status.
///
/// Quota consumption, per-customer caps, the sponsor budget gate and voucher-claim
/// availability stay in the calling services because they need the transaction.
/// </summary>
public static class PromotionEligibility
{
    /// <summary>
    /// Status/window/quota/min-order rules that need no vehicle or participation
    /// context. Safe to call before server-side pricing.
    /// </summary>
    public static string? CheckBasics(Promotion promo, DateTime now, decimal? orderAmount = null)
    {
        if (!promo.IsActive)
            return "Mã khuyến mãi đã bị vô hiệu hóa.";
        // Every non-Approved state is unusable. The repository filter and this rule
        // must agree, otherwise preview could advertise a voucher that checkout
        // rejects — notably PendingAdmin, which waits for a second, different admin
        // before any platform money is committed.
        if (promo.ApprovalStatus == "Pending")
            return "Mã khuyến mãi đang chờ chủ xe duyệt.";
        if (promo.ApprovalStatus == "PendingAdmin")
            return "Mã khuyến mãi đang chờ admin thứ hai duyệt.";
        if (promo.ApprovalStatus == "Rejected")
            return "Mã khuyến mãi đã bị từ chối.";
        if (promo.ApprovalStatus != "Approved")
            return "Mã khuyến mãi chưa được duyệt.";
        if (promo.StartAt > now)
            return "Mã khuyến mãi chưa đến hạn sử dụng.";
        if (promo.EndAt.HasValue && promo.EndAt.Value < now)
            return "Mã khuyến mãi đã hết hạn.";
        if (promo.UsageCount >= promo.MaxUsageCount)
            return "Mã khuyến mãi đã hết lượt sử dụng.";
        if (orderAmount.HasValue && promo.MinOrderAmount.HasValue && orderAmount.Value < promo.MinOrderAmount.Value)
            return $"Đơn hàng tối thiểu {promo.MinOrderAmount.Value:N0}đ để sử dụng mã này.";
        return null;
    }

    /// <summary>
    /// Full rule. <paramref name="vehicle"/> is required whenever the promotion is
    /// owner-scoped, vehicle-type-scoped, or a global opt-in campaign.
    /// <paramref name="enforceParticipation"/> is false only for legacy callers/tests
    /// that have no participation repository wired; production always passes true.
    /// </summary>
    public static string? Check(
        Promotion promo,
        DateTime now,
        Vehicle? vehicle = null,
        decimal? orderAmount = null,
        string? participationStatus = null,
        bool enforceParticipation = false)
    {
        if (CheckBasics(promo, now, orderAmount) is { } basicFailure)
            return basicFailure;

        var requiresVehicle = promo.VehicleType != "All" || promo.OwnerId.HasValue;
        var requiresParticipation = enforceParticipation
            && !promo.OwnerId.HasValue
            && promo.WhoBears is "Owner" or "Shared";

        if ((requiresVehicle || requiresParticipation) && vehicle is null)
            return "Không xác định được xe áp dụng mã khuyến mãi.";

        if (vehicle is not null)
        {
            if (promo.VehicleType != "All" && promo.VehicleType != vehicle.VehicleType)
            {
                return promo.VehicleType == "Motorbike"
                    ? "Mã này chỉ áp dụng cho xe máy."
                    : "Mã này chỉ áp dụng cho ô tô.";
            }

            // Owner scope applies to Owner, Shared AND System promotions.
            if (promo.OwnerId.HasValue && vehicle.OwnerId != promo.OwnerId.Value)
                return "Mã khuyến mãi này chỉ áp dụng cho xe thuộc chủ xe được chỉ định.";

            if (requiresParticipation)
            {
                return participationStatus switch
                {
                    OwnerPromotionParticipationStatuses.Accepted => null,
                    OwnerPromotionParticipationStatuses.Rejected
                        => "Chủ xe đã từ chối tham gia chiến dịch khuyến mãi này.",
                    OwnerPromotionParticipationStatuses.Withdrawn
                        => "Chủ xe đã rút khỏi chiến dịch khuyến mãi này.",
                    _ => "Chủ xe của xe bạn chọn chưa đăng ký tham gia chiến dịch này. Mã chỉ áp dụng cho xe của chủ xe đã tham gia.",
                };
            }
        }

        return null;
    }

    /// <summary>True when the owner must opt in before the code can be used.</summary>
    public static bool RequiresOwnerOptIn(Promotion promo)
        => !promo.OwnerId.HasValue && promo.WhoBears is "Owner" or "Shared";
}
