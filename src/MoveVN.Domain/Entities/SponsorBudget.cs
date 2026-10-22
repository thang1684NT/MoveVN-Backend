namespace MoveVN.Domain.Entities;

/// <summary>
/// Atomic budget ledger for platform-sponsored vouchers (P1).
/// One row per budget period; <see cref="Committed"/> is the running total of
/// reservations that are currently consuming budget. Updated with a conditional
/// UPDATE inside the caller's transaction so concurrent bookings for the same
/// period serialize on the row lock and can never overshoot <see cref="BudgetTotal"/>.
/// Persisted in <c>sponsor_budget_counters</c>.
/// </summary>
public class SponsorBudgetCounter
{
    public string PeriodKey { get; set; } = string.Empty;
    public decimal BudgetTotal { get; set; }
    public decimal Committed { get; set; }
    public DateTime UpdatedAt { get; set; } = DateTime.UtcNow;
}

/// <summary>
/// One reservation of sponsor budget for a booking (P1). Links to the booking and
/// promotion; <see cref="Status"/> moves Held -> Committed (settled) or Held ->
/// Released (cancelled). <see cref="IdempotencyKey"/> is UNIQUE so retries and
/// double-release are no-ops. Persisted in <c>sponsor_budget_reservations</c>.
/// </summary>
public class SponsorBudgetReservation
{
    public long Id { get; set; }
    public string PeriodKey { get; set; } = string.Empty;
    public long PromotionId { get; set; }
    public long BookingId { get; set; }
    public decimal Amount { get; set; }
    public decimal BudgetTotal { get; set; }
    public string Status { get; set; } = "Held";
    public string IdempotencyKey { get; set; } = string.Empty;
    public DateTime CreatedAt { get; set; } = DateTime.UtcNow;
    public DateTime UpdatedAt { get; set; } = DateTime.UtcNow;
    public DateTime? ReleasedAt { get; set; }
}
