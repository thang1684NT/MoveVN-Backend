namespace MoveVN.Domain.Entities;

/// <summary>
/// One confirmed collection against a <see cref="BookingFeeReceivable"/> (D3-A).
/// Append-only history: a row exists ONLY after money was actually received
/// (no row means no collection). Idempotent per <see cref="IdempotencyKey"/>.
/// </summary>
public class BookingFeeReceivablePayment
{
    public long Id { get; set; }
    public long FeeReceivableId { get; set; }
    public long BookingId { get; set; }
    public decimal Amount { get; set; }
    public string Method { get; set; } = string.Empty;
    public long? ReferenceId { get; set; }
    public string IdempotencyKey { get; set; } = string.Empty;
    public string? Note { get; set; }
    public DateTime CreatedAt { get; set; } = DateTime.UtcNow;
}
