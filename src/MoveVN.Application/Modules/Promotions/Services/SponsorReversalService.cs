using System.Text.Json;
using MoveVN.Application.Modules.AuditLogs.Interfaces;
using MoveVN.Application.Modules.Promotions.Interfaces;
using MoveVN.Application.Modules.Promotions.Services;
using MoveVN.Domain.Enums;

namespace MoveVN.Application.Modules.Promotions.Services;

public sealed record SponsorReversalResult(int Cancelled, int FlaggedForRecovery, bool BudgetReleased);

public interface ISponsorReversalService
{
    /// <summary>
    /// Reverses sponsor accounting for a cancelled booking without deleting or
    /// editing posted ledger transactions:
    ///  - obligation not yet paid  -> Cancelled (and budget reservation released)
    ///  - obligation already paid  -> RecoveryPending (budget stays spent; a human
    ///    must approve recovery — no automatic debit of the owner wallet)
    /// Idempotent: terminal obligations are left untouched, and a retry after a
    /// paid obligation was flagged never releases the budget as if nothing was paid.
    /// "Paid" is decided by <c>PaidAmount &gt; 0</c>, so a partially disbursed
    /// obligation also keeps the budget spent.
    /// </summary>
    Task<SponsorReversalResult> ReverseForCancellationAsync(long bookingId, string reason, CancellationToken ct = default);
}

public class SponsorReversalService : ISponsorReversalService
{
    private readonly ISponsorObligationRepository _obligations;
    private readonly ISponsorBudgetRepository? _budget;
    private readonly IAuditLogService? _audit;

    public SponsorReversalService(
        ISponsorObligationRepository obligations,
        ISponsorBudgetRepository? budget = null,
        IAuditLogService? audit = null)
    {
        _obligations = obligations;
        _budget = budget;
        _audit = audit;
    }

    public async Task<SponsorReversalResult> ReverseForCancellationAsync(long bookingId, string reason, CancellationToken ct = default)
    {
        var obligations = await _obligations.GetByBookingAsync(bookingId, ct);
        if (obligations.Count == 0)
        {
            return new SponsorReversalResult(0, 0, false);
        }

        var cancelled = 0;
        var flagged = 0;
        var anyPaid = false;

        foreach (var obligation in obligations)
        {
            // Money-moved guard. RecoveryPending means an earlier reversal already
            // detected a payout; PaidAmount covers partial disbursements that never
            // reached the terminal Paid status. Releasing the period budget in any
            // of these states would treat spent money as if it were still reserved.
            if (obligation.PaidAmount > 0m
                || obligation.Status == SponsorObligationStatus.Paid
                || obligation.Status == SponsorObligationStatus.RecoveryPending)
            {
                anyPaid = true;
            }

            if (obligation.Status == SponsorObligationStatus.Paid)
            {
                SponsorObligationLifecycle.FlagForRecovery(obligation, reason);
                _obligations.Update(obligation);
                flagged++;
            }
            else if (obligation.Status != SponsorObligationStatus.Cancelled
                     && obligation.Status != SponsorObligationStatus.RecoveryPending)
            {
                SponsorObligationLifecycle.Cancel(obligation, reason);
                _obligations.Update(obligation);
                cancelled++;
            }
        }

        await _obligations.SaveChangesAsync(ct);

        var budgetReleased = false;
        if (!anyPaid && _budget is not null)
        {
            budgetReleased = await _budget.ReleaseByBookingAsync(bookingId, ct) > 0;
        }

        if (_audit is not null)
        {
            await _audit.LogAsync(0, "System", "Sponsor.ObligationReversed", "Booking", bookingId, null,
                JsonSerializer.Serialize(new
                {
                    bookingId,
                    reason,
                    cancelled,
                    flaggedForRecovery = flagged,
                    budgetReleased,
                    requireManualApproval = anyPaid,
                }),
                ct: ct);
        }

        return new SponsorReversalResult(cancelled, flagged, budgetReleased);
    }
}
