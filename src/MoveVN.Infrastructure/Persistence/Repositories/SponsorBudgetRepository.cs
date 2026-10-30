using Microsoft.EntityFrameworkCore;
using MoveVN.Application.Modules.Promotions.Interfaces;
using MoveVN.Domain.Entities;
using MoveVN.Infrastructure.Persistence;

namespace MoveVN.Infrastructure.Persistence.Repositories;

/// <summary>
/// PostgreSQL/Sqlite-compatible atomic sponsor-budget ledger (P1). The critical
/// reserve step is a single conditional UPDATE on the period counter row, which
/// takes a row lock; concurrent transactions serialize and re-evaluate against the
/// latest committed value, so the period budget can never be overshot. All writes
/// use the ambient DbContext transaction, so reserve + downstream obligation insert
/// commit or roll back together.
/// </summary>
public class SponsorBudgetRepository : ISponsorBudgetRepository
{
    private readonly AppDbContext _db;

    public SponsorBudgetRepository(AppDbContext db)
    {
        _db = db;
    }

    public async Task<bool> TryReserveAsync(
        string periodKey,
        decimal budgetTotal,
        decimal amount,
        long promotionId,
        long bookingId,
        string idempotencyKey,
        CancellationToken ct = default)
    {
        // Fail closed: a non-positive budget is an invalid configuration, never
        // "unlimited". Callers must validate the config before reserving.
        if (amount < 0m || budgetTotal <= 0m)
        {
            return false;
        }

        var existing = await GetReservationByKeyAsync(idempotencyKey, ct);
        if (existing is not null)
        {
            // Idempotent retry: the unit is already accounted for unless it was released.
            return !string.Equals(existing.Status, "Released", StringComparison.Ordinal);
        }

        var now = DateTime.UtcNow;

        await _db.Database.ExecuteSqlRawAsync(
            "INSERT INTO sponsor_budget_counters (period_key, budget_total, committed, updated_at) " +
            "VALUES ({0}, {1}, 0, {2}) ON CONFLICT (period_key) DO NOTHING",
            new object[] { periodKey, budgetTotal, now },
            ct);

        // Atomic guard: only commit the increment when the period budget allows it.
        // The SQL no longer carries a "0 = unlimited" branch; a non-positive budget
        // was rejected above. CAST(... AS NUMERIC) keeps decimal math and comparison
        // correct on both PostgreSQL (numeric) and Sqlite (decimal stored as TEXT).
        var affected = await _db.Database.ExecuteSqlRawAsync(
            "UPDATE sponsor_budget_counters " +
            "SET committed = CAST(committed AS NUMERIC) + CAST({0} AS NUMERIC), budget_total = {1}, updated_at = {2} " +
            "WHERE period_key = {3} AND CAST(committed AS NUMERIC) + CAST({0} AS NUMERIC) <= CAST({1} AS NUMERIC)",
            new object[] { amount, budgetTotal, now, periodKey },
            ct);

        if (affected == 0)
        {
            return false;
        }

        await _db.Database.ExecuteSqlRawAsync(
            "INSERT INTO sponsor_budget_reservations " +
            "(period_key, promotion_id, booking_id, amount, budget_total, status, idempotency_key, created_at, updated_at, released_at) " +
            "VALUES ({0}, {1}, {2}, {3}, {4}, {5}, {6}, {7}, {8}, NULL)",
            new object[] { periodKey, promotionId, bookingId, amount, budgetTotal, "Held", idempotencyKey, now, now },
            ct);

        return true;
    }

    public async Task<bool> ReleaseAsync(string idempotencyKey, CancellationToken ct = default)
    {
        var reservation = await GetReservationByKeyAsync(idempotencyKey, ct);
        if (reservation is null || string.Equals(reservation.Status, "Released", StringComparison.Ordinal))
        {
            return false;
        }

        var now = DateTime.UtcNow;

        var updated = await _db.Database.ExecuteSqlRawAsync(
            "UPDATE sponsor_budget_reservations SET status = 'Released', released_at = {0}, updated_at = {0} " +
            "WHERE idempotency_key = {1} AND status <> 'Released'",
            new object[] { now, idempotencyKey },
            ct);

        if (updated == 0)
        {
            return false;
        }

        await _db.Database.ExecuteSqlRawAsync(
            "UPDATE sponsor_budget_counters " +
            "SET committed = CAST(committed AS NUMERIC) - CAST({0} AS NUMERIC), updated_at = {1} " +
            "WHERE period_key = {2} AND CAST(committed AS NUMERIC) >= CAST({0} AS NUMERIC)",
            new object[] { reservation.Amount, now, reservation.PeriodKey },
            ct);

        return true;
    }

    public async Task<int> ReleaseByBookingAsync(long bookingId, CancellationToken ct = default)
    {
        // Only reservations that are still "Held" may be freed. "Committed" is set
        // by CommitByBookingAsync once the escrow settled (money already disbursed),
        // so a later cancellation/reversal must never return that budget to the pool.
        var keys = await _db.SponsorBudgetReservations
            .Where(r => r.BookingId == bookingId && r.Status == "Held")
            .Select(r => r.IdempotencyKey)
            .ToListAsync(ct);

        var released = 0;
        foreach (var key in keys)
        {
            if (await ReleaseAsync(key, ct))
            {
                released++;
            }
        }

        return released;
    }

    public async Task<int> CommitByBookingAsync(long bookingId, CancellationToken ct = default)
    {
        var now = DateTime.UtcNow;
        return await _db.Database.ExecuteSqlRawAsync(
            "UPDATE sponsor_budget_reservations SET status = 'Committed', updated_at = {0} " +
            "WHERE booking_id = {1} AND status = 'Held'",
            new object[] { now, bookingId },
            ct);
    }

    public async Task<decimal> GetCommittedAsync(string periodKey, CancellationToken ct = default)
    {
        var value = await _db.SponsorBudgetCounters
            .Where(c => c.PeriodKey == periodKey)
            .Select(c => (decimal?)c.Committed)
            .FirstOrDefaultAsync(ct);
        return value ?? 0m;
    }

    public async Task<decimal> GetBudgetTotalAsync(string periodKey, CancellationToken ct = default)
    {
        var value = await _db.SponsorBudgetCounters
            .Where(c => c.PeriodKey == periodKey)
            .Select(c => (decimal?)c.BudgetTotal)
            .FirstOrDefaultAsync(ct);
        return value ?? 0m;
    }

    public Task<SponsorBudgetReservation?> GetReservationByKeyAsync(string idempotencyKey, CancellationToken ct = default)
        => _db.SponsorBudgetReservations.FirstOrDefaultAsync(r => r.IdempotencyKey == idempotencyKey, ct);

    public Task<List<SponsorBudgetReservation>> GetReservationsByBookingAsync(long bookingId, CancellationToken ct = default)
        => _db.SponsorBudgetReservations.Where(r => r.BookingId == bookingId).ToListAsync(ct);
}
