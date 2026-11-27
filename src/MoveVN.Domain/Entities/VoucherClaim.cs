namespace MoveVN.Domain.Entities;

public class VoucherClaim
{
    public long Id { get; set; }
    public long CustomerId { get; set; }
    public long PromotionId { get; set; }
    public DateTime ClaimedAt { get; set; } = DateTime.UtcNow;
    public DateTime? UsedAt { get; set; }
    public long? BookingId { get; set; }

    // Snapshot of promotion terms at claim time (immutable)
    // Protects customer from retroactive promotion changes
    public string? SnapshotDiscountType { get; set; }
    public decimal? SnapshotDiscountValue { get; set; }
    public decimal? SnapshotMaxDiscountAmount { get; set; }
    public string? SnapshotVehicleType { get; set; }
    public string? SnapshotWhoBears { get; set; }
    public decimal? SnapshotOwnerBearsPercent { get; set; }
    public decimal? SnapshotMinOrderAmount { get; set; }
    public DateTime? SnapshotStartAt { get; set; }
    public DateTime? SnapshotEndAt { get; set; }

    // NEW: Operational state snapshot at claim time
    public string? SnapshotApprovalStatus { get; set; }
    public bool? SnapshotIsActive { get; set; }
    public long? SnapshotOwnerId { get; set; }
    public long? SnapshotCreatedByUserId { get; set; }

    // Legacy claim flag (pre-migration claims have NULL snapshots)
    public bool IsLegacyClaim { get; set; } = false;
}
