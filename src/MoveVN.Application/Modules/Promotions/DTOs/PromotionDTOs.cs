using System.ComponentModel.DataAnnotations;

namespace MoveVN.Application.Modules.Promotions.DTOs;

public class CreatePromotionRequest
{
    [Required(ErrorMessage = "Mã khuyến mãi là bắt buộc.")]
    public string Code { get; set; } = string.Empty;

    [Required(ErrorMessage = "Tên khuyến mãi là bắt buộc.")]
    public string Name { get; set; } = string.Empty;
    public string? Description { get; set; }
    public string DiscountType { get; set; } = "Fixed";
    public decimal DiscountValue { get; set; }
    public decimal? MaxDiscountAmount { get; set; }
    public decimal? MinOrderAmount { get; set; }
    public string VehicleType { get; set; } = "All";
    public string WhoBears { get; set; } = "System";
    public decimal? OwnerBearsPercent { get; set; }
    public long? OwnerId { get; set; }
    public DateTime StartAt { get; set; }
    public DateTime? EndAt { get; set; }
    public int MaxUsageCount { get; set; } = 100;
}

public class UpdatePromotionRequest
{
    public string? Name { get; set; }
    public string? Description { get; set; }
    public string? DiscountType { get; set; }
    public decimal? DiscountValue { get; set; }
    public decimal? MaxDiscountAmount { get; set; }
    public decimal? MinOrderAmount { get; set; }
    public string? VehicleType { get; set; }
    public string? WhoBears { get; set; }
    public decimal? OwnerBearsPercent { get; set; }
    public DateTime? StartAt { get; set; }
    public DateTime? EndAt { get; set; }
    public int? MaxUsageCount { get; set; }
    public bool? IsActive { get; set; }

    // Nullable DTOs cannot distinguish "field omitted" from "set to null".
    // The admin form always sends every field, so an explicit null is required
    // to clear an optional value (no end date / no maximum discount).
    public bool? ClearEndAt { get; set; }
    public bool? ClearMaxDiscountAmount { get; set; }
    public bool? ClearMinOrderAmount { get; set; }
}

public class PromotionResponse
{
    public long Id { get; set; }
    public string Code { get; set; } = string.Empty;
    public string Name { get; set; } = string.Empty;
    public string? Description { get; set; }
    public string DiscountType { get; set; } = string.Empty;
    public decimal DiscountValue { get; set; }
    public decimal? MaxDiscountAmount { get; set; }
    public decimal? MinOrderAmount { get; set; }
    public string VehicleType { get; set; } = string.Empty;
    public string WhoBears { get; set; } = string.Empty;
    public decimal? OwnerBearsPercent { get; set; }
    public long? OwnerId { get; set; }
    public string? OwnerName { get; set; }
    public DateTime StartAt { get; set; }
    public DateTime? EndAt { get; set; }
    public int MaxUsageCount { get; set; }
    public int UsageCount { get; set; }
    public bool IsActive { get; set; }
    public string ApprovalStatus { get; set; } = "Approved";
    public string CreatedByRole { get; set; } = "Admin";
    /// <summary>Admin who created a platform-funded voucher (two-step approval).</summary>
    public long? CreatedByUserId { get; set; }
    public DateTime CreatedAt { get; set; }

    // ---- scope + owner opt-in (read-only projection) ----
    /// <summary>System | OwnerSpecific | GlobalOwnerCampaign | GlobalSharedCampaign</summary>
    public string Scope { get; set; } = "System";
    /// <summary>Current owner's participation status (owner endpoints only).</summary>
    public string? ParticipationStatus { get; set; }
    public int AcceptedOwnerCount { get; set; }
    public int RejectedOwnerCount { get; set; }
    public int WithdrawnOwnerCount { get; set; }
    public int PendingOwnerCount { get; set; }
}

public class ApplyPromotionRequest
{
    public string Code { get; set; } = string.Empty;
    public long VehicleId { get; set; }

    /// <summary>
    /// Deprecated and intentionally ignored. The preview always prices the rental
    /// on the server from <see cref="VehicleId"/> + <see cref="StartDate"/> +
    /// <see cref="EndDate"/>; keeping the property only preserves the wire shape
    /// for older clients. Never use it for discount arithmetic.
    /// </summary>
    public decimal TotalAmount { get; set; }

    /// <summary>
    /// Required rental window. The server prices the rental itself (same quote +
    /// long-rental tiers as booking creation), so the preview can never be steered
    /// by a client-supplied price.
    /// </summary>
    public DateTime? StartDate { get; set; }
    public DateTime? EndDate { get; set; }
}

public class ApplyPromotionResponse
{
    public bool Success { get; set; }
    public string? Message { get; set; }
    public long PromotionId { get; set; }
    public string Code { get; set; } = string.Empty;
    public decimal DiscountAmount { get; set; }
    public decimal SystemPaidAmount { get; set; }
    public decimal OwnerPaidAmount { get; set; }
    public decimal FinalAmount { get; set; }

    /// <summary>Rental amount the discount was computed on (server price when dates were sent).</summary>
    public decimal RentalAmount { get; set; }
    /// <summary>True when <see cref="RentalAmount"/> came from the server pricing quote, not the client.</summary>
    public bool PricedByServer { get; set; }
}

public class PromotionUsageResponse
{
    public long Id { get; set; }
    public long PromotionId { get; set; }
    public string PromotionCode { get; set; } = string.Empty;
    public long BookingId { get; set; }
    public string BookingCode { get; set; } = string.Empty;
    public long UserId { get; set; }
    public string? UserName { get; set; }
    public decimal DiscountAmount { get; set; }
    public decimal SystemPaidAmount { get; set; }
    public decimal OwnerPaidAmount { get; set; }
    /// <summary>Snapshot of Promotion.WhoBears when the voucher was applied.</summary>
    public string? WhoBears { get; set; }
    /// <summary>Owner the OwnerShare was attributed to (null for System-only).</summary>
    public long? PromotionOwnerId { get; set; }
    public DateTime CreatedAt { get; set; }
    public bool IsReleased { get; set; }
    public DateTime? ReleasedAt { get; set; }
    public string? ReleaseReason { get; set; }
}

/// <summary>
/// Operational attribution totals over PromotionUsage rows (F1, read-only).
/// These are ALLOCATION annotations summed for monitoring — NOT cash paid,
/// NOT accounting revenue/expense. Must never be presented as settled money.
/// </summary>
public class SponsorAttributionSummary
{
    public long PromotionId { get; set; }
    public int UsageCount { get; set; }
    public int BookingCount { get; set; }
    public decimal TotalDiscountAmount { get; set; }
    public decimal TotalSystemShare { get; set; }
    public decimal TotalOwnerShare { get; set; }
}

/// <summary>
/// Reliability states for the "sponsor paid" pillar. Until an approved
/// disbursement ledger exists, actual cash paid to/by a sponsor cannot be
/// derived from obligations or attribution, so it is reported as
/// <see cref="NotTracked"/> with a null amount rather than a misleading 0.
/// </summary>
public static class SponsorPaidStatuses
{
    public const string NotTracked = "NotTracked";
    public const string Tracked = "Tracked";
}

/// <summary>
/// Read-only per-booking sponsor statement (F1 groundwork).
/// Separates FOUR pillars that must never be conflated:
/// 1. attribution sums (annotations from PromotionUsage),
/// 2. recorded obligations (undertaking states, not cash),
/// 3. verified net collection (gateway-confirmed deposit cash),
/// 4. sponsor paid (confirmed disbursement cash, only when a reliable source
///    exists — currently always <see cref="SponsorPaidStatuses.NotTracked"/>).
/// Sponsor paid is NEVER inferred from obligations or attribution: when no
/// reliable ledger exists, <see cref="SponsorPaid"/> stays null and its status
/// is <see cref="SponsorPaidStatuses.NotTracked"/>. Pending/unverified money is
/// excluded by construction. Nothing here authorizes spending.
/// </summary>
public class BookingSponsorStatement
{
    public long BookingId { get; set; }
    public decimal AttributedDiscount { get; set; }
    public decimal AttributedOwnerShare { get; set; }
    public decimal AttributedSystemShare { get; set; }
    public decimal VerifiedCollected { get; set; }
    /// <summary>Confirmed sponsor disbursement cash; null when not determinable.</summary>
    public decimal? SponsorPaid { get; set; }
    /// <summary>See <see cref="SponsorPaidStatuses"/>.</summary>
    public string SponsorPaidStatus { get; set; } = SponsorPaidStatuses.NotTracked;
    public List<SponsorObligationLine> Obligations { get; set; } = [];

    // ---- D1-A / D2-A / D3-A reconciliation (read from persisted state) ----
    public decimal VoucherApplied { get; set; }
    public decimal OwnerShareOfVoucher { get; set; }
    public decimal PlatformShareOfVoucher { get; set; }
    /// <summary>True when the voucher attribution is reconstructed from cancelled obligations
    /// (promotion usage released), so attribution keeps the original value but is flagged as cancelled.</summary>
    public bool VoucherCancelled { get; set; }
    public decimal SponsorObligationAmount { get; set; }
    public decimal SponsorPaidAmount { get; set; }
    public decimal SponsorRemainingToPay { get; set; }
    public decimal PlatformFeeDue { get; set; }
    public decimal PlatformFeeCollected { get; set; }
    public decimal FeeReceivableDue { get; set; }
    public decimal FeeReceivableCollected { get; set; }
    public decimal FeeReceivableWaived { get; set; }
    public decimal FeeReceivableOutstanding { get; set; }
    public string? FeeReceivableStatus { get; set; }
    public string? EscrowStatus { get; set; }
    public decimal EscrowAmount { get; set; }
    public DateTime? EscrowSettledAt { get; set; }
    public string PayoutStatus { get; set; } = "Unknown";
}

/// <summary>Read-only sponsor budget / feature-flag snapshot for Admin reconciliation.</summary>
public class SponsorBudgetSnapshot
{
    public bool FeatureEnabled { get; set; }
    public bool RecordObligationEnabled { get; set; }
    public decimal BudgetTotal { get; set; }
    public decimal BudgetCommitted { get; set; }
    public decimal BudgetSpent { get; set; }
    public decimal BudgetRemaining { get; set; }
    public int BudgetPeriodDays { get; set; }
    public DateTime PeriodStart { get; set; }
    public decimal MaxPerVoucher { get; set; }
}

public class CollectFeeReceivableRequest
{
    public decimal Amount { get; set; }
    public string Method { get; set; } = "Manual";
    public long? ReferenceId { get; set; }
    public string IdempotencyKey { get; set; } = string.Empty;
    public string? Note { get; set; }
}

public class WaiveFeeReceivableRequest
{
    public decimal Amount { get; set; }
    public string Reason { get; set; } = string.Empty;
}

public class FeeReceivableResponse
{
    public long Id { get; set; }
    public long BookingId { get; set; }
    public long OwnerId { get; set; }
    public decimal AmountDue { get; set; }
    public decimal AmountCollected { get; set; }
    public decimal AmountOutstanding { get; set; }
    public string Status { get; set; } = string.Empty;
    public List<FeeReceivablePaymentResponse> Payments { get; set; } = [];
}

public class FeeReceivablePaymentResponse
{
    public long Id { get; set; }
    public decimal Amount { get; set; }
    public string Method { get; set; } = string.Empty;
    public long? ReferenceId { get; set; }
    public string? Note { get; set; }
    public DateTime CreatedAt { get; set; }
}

public class SponsorObligationLine
{
    public long Id { get; set; }
    public long PromotionId { get; set; }
    public string? PromotionCode { get; set; }
    public string SponsorType { get; set; } = string.Empty;
    public decimal DiscountAmount { get; set; }
    public decimal OwnerShare { get; set; }
    public decimal ObligatedAmount { get; set; }
    public decimal EligibleAmount { get; set; }
    public decimal PaidAmount { get; set; }
    public decimal CancelledAmount { get; set; }
    public string Status { get; set; } = string.Empty;
}

/// <summary>Owner accepts or rejects an Admin-published global campaign.</summary>
public class SetPromotionParticipationRequest
{
    /// <summary>True = join, false = reject/withdraw (depending on current status).</summary>
    public bool Accept { get; set; }
}

public class PromotionParticipationResponse
{
    public long PromotionId { get; set; }
    public long OwnerId { get; set; }
    public string Status { get; set; } = string.Empty;
    public DateTime? AcceptedAt { get; set; }
    public DateTime? RejectedAt { get; set; }
    public DateTime? WithdrawnAt { get; set; }
    public DateTime UpdatedAt { get; set; }
}

/// <summary>Minimal owner identity for the Admin promotion owner picker.</summary>
public class PromotionOwnerOptionResponse
{
    public long Id { get; set; }
    public string FullName { get; set; } = string.Empty;
    public string Email { get; set; } = string.Empty;
    public string? Phone { get; set; }
}
