namespace MoveVN.Domain.Entities;

/// <summary>
/// A platform-fee shortfall the OWNER owes MoveVN for one booking (D3-A).
/// Raised at completion settlement when <c>platformFeeDue &gt; platformFeeCollected</c>
/// (escrow cannot cover the whole platform fee, typically because a large OWNER
/// voucher shrank the deposit). This is a debt record only: it never autorizes
/// an implicit wallet debit, and the owner payout is gated while it is open.
/// Amounts are whole VND.
/// </summary>
public class BookingFeeReceivable
{
    public long Id { get; set; }
    public long BookingId { get; set; }
    public long OwnerId { get; set; }
    public decimal AmountDue { get; set; }
    public decimal AmountCollected { get; set; }
    public decimal AmountOutstanding { get; set; }
    public string Status { get; set; } = string.Empty;
    public string IdempotencyKey { get; set; } = string.Empty;
    public string? Note { get; set; }
    public DateTime CreatedAt { get; set; } = DateTime.UtcNow;
    public DateTime UpdatedAt { get; set; } = DateTime.UtcNow;
}
