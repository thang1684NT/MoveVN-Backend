namespace MoveVN.Domain.Entities;

/// <summary>
/// Records a MoveVN sponsorship obligation for one booking voucher use.
/// This is a LIABILITY/undertaking record, never a payment receipt:
/// <c>PaidAmount</c> may only grow via a confirmed financial transaction,
/// and nothing in this record authorizes spending on its own.
/// Persisted in <c>sponsor_obligations</c> with a UNIQUE constraint on
/// <see cref="IdempotencyKey"/>; automatic recording is gated by the
/// SponsorObligationRecording flag (default OFF) and side-effect-free read
/// models never treat <c>PaidAmount</c> as verified cash.
/// Amounts are whole VND (see VoucherSponsorshipCalculator rounding).
/// </summary>
public class SponsorObligation
{
    public long Id { get; set; }
    public long BookingId { get; set; }
    public long PromotionId { get; set; }
    public string SponsorType { get; set; } = string.Empty;
    public decimal DiscountAmount { get; set; }
    public decimal OwnerShare { get; set; }
    public decimal ObligatedAmount { get; set; }
    public decimal EligibleAmount { get; set; }
    public decimal PaidAmount { get; set; }
    public decimal CancelledAmount { get; set; }
    public string Status { get; set; } = string.Empty;
    public string IdempotencyKey { get; set; } = string.Empty;
    public string? Note { get; set; }
    public DateTime CreatedAt { get; set; } = DateTime.UtcNow;
    public DateTime UpdatedAt { get; set; } = DateTime.UtcNow;
}
