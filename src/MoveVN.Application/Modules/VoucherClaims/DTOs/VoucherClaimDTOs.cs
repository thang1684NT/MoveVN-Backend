namespace MoveVN.Application.Modules.VoucherClaims.DTOs;

public class VoucherClaimResponse
{
    public long Id { get; set; }
    public long PromotionId { get; set; }
    public string Code { get; set; } = string.Empty;
    public string Name { get; set; } = string.Empty;
    public string? Description { get; set; }
    public string DiscountType { get; set; } = string.Empty;
    public decimal DiscountValue { get; set; }
    public decimal? MaxDiscountAmount { get; set; }
    public decimal? MinOrderAmount { get; set; }
    public string VehicleType { get; set; } = string.Empty;
    public DateTime? StartAt { get; set; }
    public DateTime? EndAt { get; set; }
    public int MaxUsageCount { get; set; }
    public int UsageCount { get; set; }
    public DateTime ClaimedAt { get; set; }
    public DateTime? UsedAt { get; set; }
    public long? BookingId { get; set; }

    /// <summary>
    /// Campaign-wide facts used by the wallet UI. A voucher lives in the wallet as
    /// soon as it is claimed and still in its validity window — it does NOT mean it
    /// is usable on every vehicle. Per-vehicle eligibility (owner scope, owner
    /// opt-in, vehicle type) stays in <c>PromotionEligibility</c> and is evaluated
    /// at checkout with the actual vehicle.
    /// </summary>
    public string WhoBears { get; set; } = "Owner";
    public long? OwnerId { get; set; }
    public string? OwnerName { get; set; }
    public bool IsActive { get; set; } = true;
    public string ApprovalStatus { get; set; } = "Approved";
    public bool RequiresOwnerOptIn { get; set; }
    public int AcceptedOwnerCount { get; set; }
    public int TotalOwnerCount { get; set; }

    /// <summary>
    /// Machine-readable campaign-level warning code
    /// (<c>CampaignPaused</c>, <c>CampaignNotApproved</c>, <c>NoParticipatingOwner</c>)
    /// so clients can localize it. Null when there is no campaign-wide problem.
    /// </summary>
    public string? AvailabilityReasonCode { get; set; }

    /// <summary>Human readable Vietnamese fallback for <see cref="AvailabilityReasonCode"/>.</summary>
    public string? AvailabilityReason { get; set; }
}

public class VoucherHuntItem
{
    public long PromotionId { get; set; }
    public string Code { get; set; } = string.Empty;
    public string Name { get; set; } = string.Empty;
    public string? Description { get; set; }
    public string DiscountType { get; set; } = string.Empty;
    public decimal DiscountValue { get; set; }
    public decimal? MaxDiscountAmount { get; set; }
    public decimal? MinOrderAmount { get; set; }
    public string VehicleType { get; set; } = string.Empty;
    public DateTime? StartAt { get; set; }
    public DateTime? EndAt { get; set; }
    public int MaxUsageCount { get; set; }
    public int UsageCount { get; set; }
    public bool IsClaimed { get; set; }
}
