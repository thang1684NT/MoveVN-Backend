using Microsoft.Data.Sqlite;
using Microsoft.EntityFrameworkCore;
using MoveVN.Application.Modules.Promotions.Services;
using MoveVN.Domain.Enums;
using MoveVN.Infrastructure.Persistence;
using MoveVN.Infrastructure.Persistence.Repositories;

namespace MoveVN.Tests;

// P2: reimbursement/reversal on cancellation, on a real (Sqlite) transaction store.
public class SponsorReversalTests
{
    private const string Period = "2026-10-01";

    private static async Task<(AppDbContext ctx, SqliteConnection conn)> CreateDbAsync()
    {
        var conn = new SqliteConnection("DataSource=:memory:");
        await conn.OpenAsync();
        var options = new DbContextOptionsBuilder<AppDbContext>().UseSqlite(conn).Options;
        var ctx = new AppDbContext(options);
        await ctx.Database.EnsureCreatedAsync();
        return (ctx, conn);
    }

    private static SponsorReversalService Reversal(AppDbContext ctx)
        => new(new SponsorObligationRepository(ctx), new SponsorBudgetRepository(ctx));

    private static SponsorBudgetRepository Budget(AppDbContext ctx) => new(ctx);

    private static SponsorObligationRepository Obligations(AppDbContext ctx) => new(ctx);

    [Fact]
    public async Task Cancel_before_settlement_cancels_obligation_and_releases_budget()
    {
        var (ctx, conn) = await CreateDbAsync();
        await using var _ = conn;
        var obligation = SponsorObligationLifecycle.CreateObligation(1, 7, SponsorType.System, 200_000m, 200_000m, "ob_1");
        await Obligations(ctx).AddAsync(obligation);
        await Obligations(ctx).SaveChangesAsync();
        await Budget(ctx).TryReserveAsync(Period, 1_000_000m, 200_000m, 7, 1, "sponsor_budget_1");

        var result = await Reversal(ctx).ReverseForCancellationAsync(1, "Booking cancelled");

        Assert.Equal(1, result.Cancelled);
        Assert.Equal(0, result.FlaggedForRecovery);
        Assert.True(result.BudgetReleased);

        var stored = (await Obligations(ctx).GetByBookingAsync(1)).Single();
        Assert.Equal(SponsorObligationStatus.Cancelled, stored.Status);
        Assert.Equal(200_000m, stored.CancelledAmount);
        Assert.Equal(0m, await Budget(ctx).GetCommittedAsync(Period));
    }

    [Fact]
    public async Task Cancel_after_settlement_flags_recovery_and_keeps_spent_budget()
    {
        var (ctx, conn) = await CreateDbAsync();
        await using var _ = conn;
        var obligation = SponsorObligationLifecycle.CreateObligation(2, 8, SponsorType.System, 200_000m, 200_000m, "ob_2");
        SponsorObligationLifecycle.GrantEligibility(obligation, 200_000m);
        SponsorObligationLifecycle.RecordPayment(obligation, 200_000m);
        await Obligations(ctx).AddAsync(obligation);
        await Obligations(ctx).SaveChangesAsync();
        await Budget(ctx).TryReserveAsync(Period, 1_000_000m, 200_000m, 8, 2, "sponsor_budget_2");

        var result = await Reversal(ctx).ReverseForCancellationAsync(2, "Booking cancelled after payout");

        Assert.Equal(0, result.Cancelled);
        Assert.Equal(1, result.FlaggedForRecovery);
        Assert.False(result.BudgetReleased);

        var stored = (await Obligations(ctx).GetByBookingAsync(2)).Single();
        Assert.Equal(SponsorObligationStatus.RecoveryPending, stored.Status);
        // Money was already disbursed, budget stays spent until a human approves recovery.
        Assert.Equal(200_000m, await Budget(ctx).GetCommittedAsync(Period));
    }

    [Fact]
    public async Task Reversal_is_idempotent()
    {
        var (ctx, conn) = await CreateDbAsync();
        await using var _ = conn;
        var obligation = SponsorObligationLifecycle.CreateObligation(3, 7, SponsorType.System, 100_000m, 100_000m, "ob_3");
        await Obligations(ctx).AddAsync(obligation);
        await Obligations(ctx).SaveChangesAsync();
        await Budget(ctx).TryReserveAsync(Period, 1_000_000m, 100_000m, 7, 3, "sponsor_budget_3");

        var first = await Reversal(ctx).ReverseForCancellationAsync(3, "cancel");
        var second = await Reversal(ctx).ReverseForCancellationAsync(3, "cancel again");

        Assert.True(first.BudgetReleased);
        Assert.Equal(0, second.Cancelled);
        Assert.Equal(0m, await Budget(ctx).GetCommittedAsync(Period));
    }

    [Fact]
    public async Task Retry_after_paid_reversal_never_releases_spent_budget()
    {
        var (ctx, conn) = await CreateDbAsync();
        await using var _ = conn;
        var obligation = SponsorObligationLifecycle.CreateObligation(4, 8, SponsorType.System, 200_000m, 200_000m, "ob_4");
        SponsorObligationLifecycle.GrantEligibility(obligation, 200_000m);
        SponsorObligationLifecycle.RecordPayment(obligation, 200_000m);
        await Obligations(ctx).AddAsync(obligation);
        await Obligations(ctx).SaveChangesAsync();
        await Budget(ctx).TryReserveAsync(Period, 1_000_000m, 200_000m, 8, 4, "sponsor_budget_4");

        var first = await Reversal(ctx).ReverseForCancellationAsync(4, "Booking cancelled after payout");
        // A duplicate cancel (retry, second call site, background job) sees a
        // RecoveryPending obligation. It must not free the budget as if no money left.
        var second = await Reversal(ctx).ReverseForCancellationAsync(4, "Booking cancelled after payout (retry)");

        Assert.Equal(1, first.FlaggedForRecovery);
        Assert.False(first.BudgetReleased);
        Assert.Equal(0, second.Cancelled);
        Assert.Equal(0, second.FlaggedForRecovery);
        Assert.False(second.BudgetReleased);

        var stored = (await Obligations(ctx).GetByBookingAsync(4)).Single();
        Assert.Equal(SponsorObligationStatus.RecoveryPending, stored.Status);
        Assert.Equal(200_000m, stored.PaidAmount);
        Assert.Equal(200_000m, await Budget(ctx).GetCommittedAsync(Period));
    }

    [Fact]
    public async Task Partially_paid_obligation_keeps_budget_spent()
    {
        var (ctx, conn) = await CreateDbAsync();
        await using var _ = conn;
        var obligation = SponsorObligationLifecycle.CreateObligation(5, 8, SponsorType.System, 200_000m, 200_000m, "ob_5");
        SponsorObligationLifecycle.GrantEligibility(obligation, 200_000m);
        // Paid in part: status stays Eligible, PaidAmount > 0. Releasing the whole
        // reservation would treat the disbursed half as never spent.
        SponsorObligationLifecycle.RecordPayment(obligation, 100_000m);
        await Obligations(ctx).AddAsync(obligation);
        await Obligations(ctx).SaveChangesAsync();
        await Budget(ctx).TryReserveAsync(Period, 1_000_000m, 200_000m, 8, 5, "sponsor_budget_5");

        var result = await Reversal(ctx).ReverseForCancellationAsync(5, "Booking cancelled after partial payout");

        Assert.Equal(1, result.Cancelled);
        Assert.Equal(0, result.FlaggedForRecovery);
        Assert.False(result.BudgetReleased);

        var stored = (await Obligations(ctx).GetByBookingAsync(5)).Single();
        Assert.Equal(SponsorObligationStatus.Cancelled, stored.Status);
        Assert.Equal(100_000m, stored.PaidAmount);
        Assert.Equal(100_000m, stored.CancelledAmount);
        Assert.Equal(200_000m, await Budget(ctx).GetCommittedAsync(Period));
    }

    [Fact]
    public async Task Committed_reservation_is_not_released_by_cancellation()
    {
        var (ctx, conn) = await CreateDbAsync();
        await using var _ = conn;
        var obligation = SponsorObligationLifecycle.CreateObligation(6, 8, SponsorType.System, 200_000m, 200_000m, "ob_6");
        await Obligations(ctx).AddAsync(obligation);
        await Obligations(ctx).SaveChangesAsync();
        await Budget(ctx).TryReserveAsync(Period, 1_000_000m, 200_000m, 8, 6, "sponsor_budget_6");
        Assert.Equal(1, await Budget(ctx).CommitByBookingAsync(6));

        var result = await Reversal(ctx).ReverseForCancellationAsync(6, "Booking cancelled after commit");

        Assert.Equal(1, result.Cancelled);
        Assert.False(result.BudgetReleased);
        Assert.Equal(200_000m, await Budget(ctx).GetCommittedAsync(Period));
        var reservation = await Budget(ctx).GetReservationByKeyAsync("sponsor_budget_6");
        Assert.NotNull(reservation);
        Assert.Equal("Committed", reservation!.Status);
    }

    [Fact]
    public async Task Failed_booking_transaction_rolls_back_reservation()
    {
        var (ctx, conn) = await CreateDbAsync();
        await using var _ = conn;
        var repo = Budget(ctx);

        await using (var tx = await ctx.Database.BeginTransactionAsync())
        {
            await repo.TryReserveAsync(Period, 1_000m, 400m, 7, 9, "sponsor_budget_9");
            Assert.Equal(400m, await repo.GetCommittedAsync(Period));
            await tx.RollbackAsync();
        }

        // Rollback must free the reservation so a failed booking never leaks budget.
        Assert.Equal(0m, await repo.GetCommittedAsync(Period));
        Assert.Null(await repo.GetReservationByKeyAsync("sponsor_budget_9"));
    }
}
