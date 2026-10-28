namespace MoveVN.Domain.Entities;

/// <summary>
/// One voucher application on a booking. Rows are never deleted: when a booking
/// is cancelled/rejected the row is marked <see cref="IsReleased"/> and the
/// promotion quota is returned, so reconciliation keeps the full history while
/// <c>Promotion.UsageCount</c> only counts live applications.
/// </summary>
public class PromotionUsage
{
    public long Id { get; set; }
    public long PromotionId { get; set; }
    public long BookingId { get; set; }
    public long UserId { get; set; }
    public decimal DiscountAmount { get; set; }
    public decimal SystemPaidAmount { get; set; }
    public decimal OwnerPaidAmount { get; set; }
    public DateTime CreatedAt { get; set; } = DateTime.UtcNow;

    /// <summary>True once the booking ended without completing and the quota was returned.</summary>
    public bool IsReleased { get; set; }
    public DateTime? ReleasedAt { get; set; }
    public string? ReleaseReason { get; set; }
}
