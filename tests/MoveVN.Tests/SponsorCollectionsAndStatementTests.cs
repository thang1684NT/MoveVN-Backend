using Microsoft.Data.Sqlite;
using Microsoft.EntityFrameworkCore;
using MoveVN.Application.Modules.Payments.Interfaces;
using MoveVN.Application.Modules.Payments.Services;
using MoveVN.Application.Modules.Promotions.DTOs;
using MoveVN.Application.Modules.Promotions.Interfaces;
using MoveVN.Application.Modules.Promotions.Services;
using MoveVN.Domain.Entities;
using MoveVN.Domain.Enums;
using MoveVN.Infrastructure.Persistence;
using MoveVN.Infrastructure.Persistence.Repositories;

namespace MoveVN.Tests;

// Verified collections (read-only, no side effects) and the per-booking
// sponsor statement separating attribution / obligations / verified cash.
public class SponsorCollectionsAndStatementTests
{
    private sealed class StatementContext(DbContextOptions<AppDbContext> options) : AppDbContext(options)
    {
        protected override void OnModelCreating(ModelBuilder builder)
        {
            base.OnModelCreating(builder);
            Type[] allowed = [typeof(PromotionUsage), typeof(SponsorObligation), typeof(Payment), typeof(Promotion)];
            foreach (var entity in builder.Model.GetEntityTypes().ToArray())
                if (!allowed.Contains(entity.ClrType))
                    builder.Ignore(entity.ClrType);
        }
    }

    private sealed class Fixture : IAsyncDisposable
    {
        private readonly SqliteConnection _connection = new("Data Source=:memory:");
        public AppDbContext Db { get; private set; } = null!;

        public static async Task<Fixture> CreateAsync()
        {
            var fx = new Fixture();
            await fx._connection.OpenAsync();
            fx.Db = new StatementContext(new DbContextOptionsBuilder<AppDbContext>().UseSqlite(fx._connection).Options);
            await fx.Db.Database.EnsureCreatedAsync();

            fx.Db.PromotionUsages.Add(new PromotionUsage
            {
                PromotionId = 7, BookingId = 60, UserId = 3,
                DiscountAmount = 200_000m, SystemPaidAmount = 100_000m, OwnerPaidAmount = 100_000m,
            });
            fx.Db.Set<SponsorObligation>().Add(SponsorObligationLifecycle.CreateObligation(
                60, 7, "Shared", 200_000m, 100_000m, "stmt_key_60"));
            fx.Db.Payments.AddRange(
                new Payment { BookingId = 60, PayerId = 3, Type = "BookingDeposit", Amount = 500_000m, Status = PaymentStatus.Paid, IdempotencyKey = "p1", PaidAt = DateTime.UtcNow },
                new Payment { BookingId = 60, PayerId = 3, Type = "BookingDeposit", Amount = 500_000m, Status = PaymentStatus.Pending, IdempotencyKey = "p2" },
                new Payment { BookingId = 60, PayerId = 3, Type = "BookingDeposit", Amount = 100_000m, Status = PaymentStatus.Failed, IdempotencyKey = "p3" },
                new Payment { BookingId = 60, PayerId = 3, Type = "BookingDepositTopUp", Amount = 300_000m, Status = PaymentStatus.PartiallyRefunded, RefundedAmount = 100_000m, IdempotencyKey = "p4", PaidAt = DateTime.UtcNow },
                new Payment { BookingId = 60, PayerId = 3, Type = "TopUp", Amount = 1_000_000m, Status = PaymentStatus.Paid, IdempotencyKey = "p5", PaidAt = DateTime.UtcNow },
                new Payment { BookingId = 61, PayerId = 3, Type = "BookingDeposit", Amount = 999_000m, Status = PaymentStatus.Paid, IdempotencyKey = "p6", PaidAt = DateTime.UtcNow });
            await fx.Db.SaveChangesAsync();
            return fx;
        }

        public async ValueTask DisposeAsync() => await _connection.DisposeAsync();
    }

    [Fact]
    public void NetVerified_CountsOnlyConfirmedDepositPayments()
    {
        var payments = new List<Payment>
        {
            new() { BookingId = 60, Type = "BookingDeposit", Amount = 500_000m, Status = PaymentStatus.Paid },
            new() { BookingId = 60, Type = "BookingDeposit", Amount = 500_000m, Status = PaymentStatus.Pending },
            new() { BookingId = 60, Type = "BookingDepositTopUp", Amount = 300_000m, Status = PaymentStatus.PartiallyRefunded, RefundedAmount = 100_000m },
            new() { BookingId = 60, Type = "TopUp", Amount = 1_000_000m, Status = PaymentStatus.Paid },
        }.AsEnumerable();

        // 500k paid + (300k - 100k refunded); pending link and wallet top-up excluded.
        Assert.Equal(700_000m, VerifiedBookingCollections.NetVerified(payments, 60));
    }

    [Fact]
    public void NetVerified_ClampsCorruptOverRefund_AndIgnoresOtherBookings()
    {
        var payments = new List<Payment>
        {
            new() { BookingId = 60, Type = "BookingDeposit", Amount = 100_000m, Status = PaymentStatus.Paid, RefundedAmount = 150_000m },
            new() { BookingId = 61, Type = "BookingDeposit", Amount = 999_000m, Status = PaymentStatus.Paid },
        };

        Assert.Equal(0m, VerifiedBookingCollections.NetVerified(payments, 60));
    }

    [Fact]
    public async Task Statement_SeparatesAttribution_Obligation_AndVerifiedCash()
    {
        await using var fx = await Fixture.CreateAsync();
        var svc = new SponsorObligationService(
            new SponsorObligationRepository(fx.Db),
            new PromotionRepository(fx.Db),
            new PaymentRepository(fx.Db));

        var statement = await svc.GetBookingStatementAsync(60, CancellationToken.None);

        Assert.Equal(60L, statement.BookingId);
        Assert.Equal(200_000m, statement.AttributedDiscount);
        Assert.Equal(100_000m, statement.AttributedOwnerShare);
        Assert.Equal(100_000m, statement.AttributedSystemShare);
        Assert.Equal(700_000m, statement.VerifiedCollected);
        var line = Assert.Single(statement.Obligations);
        Assert.Equal(100_000m, line.ObligatedAmount);
        Assert.Equal(0m, line.PaidAmount);
        Assert.Equal("Pending", line.Status);

        // Pillar 4 must stay "not tracked": no disbursement ledger exists, so a
        // null amount is reported instead of a misleading verified zero.
        Assert.Null(statement.SponsorPaid);
        Assert.Equal(SponsorPaidStatuses.NotTracked, statement.SponsorPaidStatus);
    }

    [Fact]
    public async Task Statement_NoVoucherBooking_IsSafeAndEmpty()
    {
        await using var fx = await Fixture.CreateAsync();
        var svc = new SponsorObligationService(
            new SponsorObligationRepository(fx.Db),
            new PromotionRepository(fx.Db),
            new PaymentRepository(fx.Db));

        var statement = await svc.GetBookingStatementAsync(777, CancellationToken.None);

        Assert.Equal(777L, statement.BookingId);
        Assert.Equal(0m, statement.AttributedDiscount);
        Assert.Equal(0m, statement.AttributedOwnerShare);
        Assert.Equal(0m, statement.AttributedSystemShare);
        Assert.Equal(0m, statement.VerifiedCollected);
        Assert.Null(statement.SponsorPaid);
        Assert.Equal(SponsorPaidStatuses.NotTracked, statement.SponsorPaidStatus);
        Assert.Empty(statement.Obligations);
    }

    [Fact]
    public async Task Statement_DoesNotDeriveSponsorPaid_FromObligationState()
    {
        await using var fx = await Fixture.CreateAsync();
        var svc = new SponsorObligationService(
            new SponsorObligationRepository(fx.Db),
            new PromotionRepository(fx.Db),
            new PaymentRepository(fx.Db));

        // Drive the obligation to its terminal Paid state (eligible 100k, paid
        // 100k). Even then the statement must NOT surface this as sponsor cash.
        var obligation = await fx.Db.Set<SponsorObligation>().SingleAsync();
        SponsorObligationLifecycle.GrantEligibility(obligation, 100_000m);
        SponsorObligationLifecycle.RecordPayment(obligation, 100_000m);
        await fx.Db.SaveChangesAsync();

        var statement = await svc.GetBookingStatementAsync(60, CancellationToken.None);

        var line = Assert.Single(statement.Obligations);
        Assert.Equal("Paid", line.Status);
        Assert.Equal(100_000m, line.PaidAmount);
        Assert.Null(statement.SponsorPaid);
        Assert.Equal(SponsorPaidStatuses.NotTracked, statement.SponsorPaidStatus);
    }

    [Fact]
    public async Task Statement_ReconstructsAttribution_FromCancelledObligation()
    {
        await using var fx = await Fixture.CreateAsync();
        var svc = new SponsorObligationService(
            new SponsorObligationRepository(fx.Db),
            new PromotionRepository(fx.Db),
            new PaymentRepository(fx.Db));

        // Booking 62 has NO promotion usage (released on cancel) but a persisted,
        // cancelled obligation. The statement must keep the original voucher value
        // (flagged as cancelled) instead of reporting 0.
        var obligation = SponsorObligationLifecycle.CreateObligation(62, 7, "System", 200_000m, 200_000m, "stmt_key_62");
        obligation.Status = SponsorObligationStatus.Cancelled;
        obligation.CancelledAmount = 200_000m;
        fx.Db.Set<SponsorObligation>().Add(obligation);
        await fx.Db.SaveChangesAsync();

        var statement = await svc.GetBookingStatementAsync(62, CancellationToken.None);

        Assert.Equal(200_000m, statement.AttributedDiscount);
        Assert.Equal(0m, statement.AttributedOwnerShare);
        Assert.Equal(200_000m, statement.AttributedSystemShare);
        Assert.True(statement.VoucherCancelled);
        var line = Assert.Single(statement.Obligations);
        Assert.Equal("Cancelled", line.Status);
        Assert.Equal(200_000m, line.DiscountAmount);
        Assert.Equal(200_000m, line.CancelledAmount);
    }
}
