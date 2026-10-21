using Microsoft.Data.Sqlite;
using Microsoft.EntityFrameworkCore;
using MoveVN.Application.Common.Exceptions;
using MoveVN.Application.Modules.Promotions.Services;
using MoveVN.Domain.Entities;
using MoveVN.Domain.Enums;
using MoveVN.Infrastructure.Persistence;
using MoveVN.Infrastructure.Persistence.Repositories;

namespace MoveVN.Tests;

// Financial-boundary tests for sponsor settlement (pre-integration).
// No policy is decided here: expectations encode invariants only
// (caps, no-unverified-money, no-partial-without-policy, no-double-record,
// manual-review routing). Cases needing an unapproved rule are marked.
public class SponsorSettlementBoundaryTests
{
    private static readonly DateTime CompletedAt = new(2026, 10, 1, 0, 0, 0, DateTimeKind.Utc);
    private static readonly TimeSpan Wait = TimeSpan.FromHours(48);

    [Fact]
    public void Eligibility_ObligationWithoutVerifiedCollection_IsNotEligible()
    {
        // 200k owed but zero VERIFIED collection backing it.
        var result = SponsorEligibilityChecker.Evaluate(new SponsorEligibilityInput(
            "Completed", CompletedAt, CompletedAt.AddDays(3), Wait,
            false, 200_000m, 0m));

        Assert.False(result.IsEligible);
        Assert.Equal(0m, result.EligibleAmount);
    }

    [Fact]
    public void Eligibility_EarmarkCountsVerifiedCollectionOnly()
    {
        // 240k nominally collected, but 140k is still pending/unverified at the
        // gateway, so only 100k verified may back eligibility. (How earmarked is
        // derived from raw payments awaits the approved D5 allocation rule; the
        // checker caps against whatever verified figure it is given.)
        var result = SponsorEligibilityChecker.Evaluate(new SponsorEligibilityInput(
            "Completed", CompletedAt, CompletedAt.AddDays(3), Wait,
            false, 200_000m, 100_000m));

        Assert.True(result.IsEligible);
        Assert.Equal(100_000m, result.EligibleAmount);
    }

    [Fact]
    public void Paid_UnreachableWithoutEligibility()
    {
        var pending = SponsorObligationLifecycle.CreateObligation(1, 1, "System", 200_000m, 200_000m, "k1");
        Assert.Throws<ValidationException>(() => SponsorObligationLifecycle.RecordPayment(pending, 200_000m));

        SponsorObligationLifecycle.Hold(pending, "review");
        Assert.Throws<ValidationException>(() => SponsorObligationLifecycle.RecordPayment(pending, 200_000m));

        Assert.NotEqual(SponsorObligationStatus.Paid, pending.Status);
    }

    [Fact]
    public void Eligibility_GrantIsNotRepeatable()
    {
        var ob = SponsorObligationLifecycle.CreateObligation(1, 1, "System", 200_000m, 200_000m, "k2");
        SponsorObligationLifecycle.GrantEligibility(ob, 120_000m);

        // No silent re-grant: a second grant (e.g. retried job) must fail loudly.
        Assert.Throws<ValidationException>(() => SponsorObligationLifecycle.GrantEligibility(ob, 120_000m));
        Assert.Equal(120_000m, ob.EligibleAmount);
    }

    [Fact]
    public void ZeroEligible_CanNeverPay()
    {
        var ob = SponsorObligationLifecycle.CreateObligation(1, 1, "System", 200_000m, 200_000m, "k3");
        SponsorObligationLifecycle.GrantEligibility(ob, 0m);

        Assert.Throws<ValidationException>(() => SponsorObligationLifecycle.RecordPayment(ob, 1m));
        Assert.NotEqual(SponsorObligationStatus.Paid, ob.Status);
    }

    [Fact]
    public void Funding_NegativePlatformBalance_IsRejected()
    {
        Assert.Throws<ValidationException>(() => SponsorFundingGate.Evaluate(100_000m, -1m, "k4"));
    }

    [Fact]
    public void Cancellation_CancelledObligation_NeedsNothing()
    {
        Assert.Equal(SponsorCancellationOutcome.NoAction,
            SponsorCancellationClassifier.Classify(SponsorObligationStatus.Cancelled, 0m, false));
    }

    [Fact]
    public void Cancellation_RecoveryPending_StaysManual()
    {
        Assert.Equal(SponsorCancellationOutcome.HoldForManualDecision,
            SponsorCancellationClassifier.Classify(SponsorObligationStatus.RecoveryPending, 200_000m, false));
    }

    private sealed class TwoPromosContext(DbContextOptions<AppDbContext> options) : AppDbContext(options)
    {
        protected override void OnModelCreating(ModelBuilder builder)
        {
            base.OnModelCreating(builder);
            foreach (var entity in builder.Model.GetEntityTypes().ToArray())
                if (entity.ClrType != typeof(SponsorObligation))
                    builder.Ignore(entity.ClrType);
        }
    }

    [Fact]
    public async Task TwoVouchers_SameBooking_StayIndependent()
    {
        await using var connection = new SqliteConnection("Data Source=:memory:");
        await connection.OpenAsync();
        await using var db = new TwoPromosContext(
            new DbContextOptionsBuilder<AppDbContext>().UseSqlite(connection).Options);
        await db.Database.EnsureCreatedAsync();

        // Same booking, two promotions, distinct idempotency keys: neither row
        // may merge into or overwrite the other.
        await db.Set<SponsorObligation>().AddAsync(
            SponsorObligationLifecycle.CreateObligation(50, 7, "System", 200_000m, 200_000m, "sponsor_b50_p7"));
        await db.Set<SponsorObligation>().AddAsync(
            SponsorObligationLifecycle.CreateObligation(50, 8, "Shared", 100_000m, 60_000m, "sponsor_b50_p8"));
        await db.SaveChangesAsync();

        var rows = await db.Set<SponsorObligation>().Where(o => o.BookingId == 50).ToListAsync();
        Assert.Equal(2, rows.Count);
        Assert.Equal(200_000m, rows.Single(r => r.PromotionId == 7).ObligatedAmount);
        Assert.Equal(60_000m, rows.Single(r => r.PromotionId == 8).ObligatedAmount);
        Assert.Equal(260_000m, rows.Sum(r => r.ObligatedAmount));
    }
}
