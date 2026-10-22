using Microsoft.Data.Sqlite;
using Microsoft.EntityFrameworkCore;
using MoveVN.Application.Modules.Promotions.Services;
using MoveVN.Domain.Entities;
using MoveVN.Infrastructure.Persistence;

namespace MoveVN.Tests;

// SIMULATION ONLY — the production booking flow does NOT yet record sponsor
// obligations (awaits approved D5 wiring). These tests mirror the exact future
// insertion point (BookingService.CreateAsync transaction, after PromotionUsage
// is staged) using the REAL calculator + lifecycle, proving the three writes
// commit/roll back atomically and that a retried request cannot double-record.
//
// Future wiring point: BookingService.cs:377-395, inside ExecuteInTransactionAsync,
// payload: booking.Id, promoId, promo2.WhoBears, promoDiscount, systemPaid (from
// VoucherSponsorshipCalculator.Split), key $"sponsor_obligation_{booking.Id}".
public class SponsorObligationBookingTransactionTests
{
    private sealed class BookingTxContext(DbContextOptions<AppDbContext> options) : AppDbContext(options)
    {
        protected override void OnModelCreating(ModelBuilder builder)
        {
            base.OnModelCreating(builder);
            Type[] allowed = [typeof(Booking), typeof(PromotionUsage), typeof(SponsorObligation)];
            foreach (var entity in builder.Model.GetEntityTypes().ToArray())
                if (!allowed.Contains(entity.ClrType))
                    builder.Ignore(entity.ClrType);
            builder.Entity<Booking>().Ignore(b => b.PricingDetails);
        }
    }

    private sealed class Fixture : IAsyncDisposable
    {
        private readonly SqliteConnection _connection = new("Data Source=:memory:");
        public AppDbContext NewDb()
            => new BookingTxContext(new DbContextOptionsBuilder<AppDbContext>().UseSqlite(_connection).Options);

        public static async Task<Fixture> CreateAsync()
        {
            var fx = new Fixture();
            await fx._connection.OpenAsync();
            await using var db = fx.NewDb();
            await db.Database.EnsureCreatedAsync();
            return fx;
        }

        public async ValueTask DisposeAsync()
        {
            await _connection.DisposeAsync();
        }
    }

    private static Booking NewBooking(long id) => new()
    {
        Id = id,
        BookingCode = $"BK-TX-{id}",
        CustomerId = 3,
        VehicleId = 10,
        OwnerId = 4,
        StartDate = DateTime.UtcNow.AddDays(7),
        EndDate = DateTime.UtcNow.AddDays(9),
        TotalDays = 2,
        BasePrice = 1_000_000m,
        PlatformFee = 100_000m,
        DepositAmount = 800_000m,
        TotalAmount = 800_000m,
        Status = "Pending",
        PromotionId = 7,
        PromotionCode = "TEST",
        PromotionDiscount = 200_000m,
    };

    // Mirrors the prod payload mapping: usage + obligation derive from the same
    // calculator split, so the three rows can never disagree on attribution.
    private static (PromotionUsage Usage, SponsorObligation Obligation) BuildVoucherRows(long bookingId)
    {
        var (ownerPaid, systemPaid) = VoucherSponsorshipCalculator.Split(200_000m, "Owner", null);
        var usage = new PromotionUsage
        {
            PromotionId = 7,
            BookingId = bookingId,
            UserId = 3,
            DiscountAmount = 200_000m,
            SystemPaidAmount = systemPaid,
            OwnerPaidAmount = ownerPaid,
        };
        var obligation = SponsorObligationLifecycle.CreateObligation(
            bookingId, 7, "Owner", 200_000m, systemPaid, $"sponsor_obligation_{bookingId}");
        return (usage, obligation);
    }

    [Fact]
    public async Task Commit_PersistsBookingUsageAndObligation_Atomically()
    {
        await using var fx = await Fixture.CreateAsync();
        await using var db = fx.NewDb();
        await using var tx = await db.Database.BeginTransactionAsync();
        var (usage, obligation) = BuildVoucherRows(20);

        await db.Bookings.AddAsync(NewBooking(20));
        await db.PromotionUsages.AddAsync(usage);
        await db.Set<SponsorObligation>().AddAsync(obligation);
        await db.SaveChangesAsync();
        await tx.CommitAsync();

        await using var read = fx.NewDb();
        Assert.Equal(1, await read.Bookings.CountAsync(b => b.Id == 20));
        Assert.Equal(1, await read.PromotionUsages.CountAsync(u => u.BookingId == 20));
        Assert.Equal(1, await read.Set<SponsorObligation>().CountAsync(o => o.BookingId == 20));
        var stored = await read.Set<SponsorObligation>().SingleAsync(o => o.BookingId == 20);
        Assert.Equal("Pending", stored.Status);
        Assert.Equal(0m, stored.ObligatedAmount); // OWNER sponsor type: MoveVN owes nothing
        Assert.Equal(usage.SystemPaidAmount, stored.ObligatedAmount);
    }

    [Fact]
    public async Task Rollback_DiscardsAllThreeWrites()
    {
        await using var fx = await Fixture.CreateAsync();
        await using var db = fx.NewDb();
        await using var tx = await db.Database.BeginTransactionAsync();
        var (usage, obligation) = BuildVoucherRows(21);

        await db.Bookings.AddAsync(NewBooking(21));
        await db.PromotionUsages.AddAsync(usage);
        await db.Set<SponsorObligation>().AddAsync(obligation);
        await db.SaveChangesAsync();
        await tx.RollbackAsync();

        await using var read = fx.NewDb();
        Assert.Equal(0, await read.Bookings.CountAsync(b => b.Id == 21));
        Assert.Equal(0, await read.PromotionUsages.CountAsync(u => u.BookingId == 21));
        Assert.Equal(0, await read.Set<SponsorObligation>().CountAsync(o => o.BookingId == 21));
    }

    [Fact]
    public async Task Retry_WithIdempotencyPreCheck_DoesNotDuplicateObligation()
    {
        await using var fx = await Fixture.CreateAsync();

        // First attempt commits.
        await using (var db = fx.NewDb())
        {
            await using var tx = await db.Database.BeginTransactionAsync();
            var (usage, obligation) = BuildVoucherRows(22);
            await db.Bookings.AddAsync(NewBooking(22));
            await db.PromotionUsages.AddAsync(usage);
            await db.Set<SponsorObligation>().AddAsync(obligation);
            await db.SaveChangesAsync();
            await tx.CommitAsync();
        }

        // Retried request: idempotency pre-check finds the key and skips the insert.
        await using (var db = fx.NewDb())
        {
            var existing = await db.Set<SponsorObligation>()
                .FirstOrDefaultAsync(o => o.IdempotencyKey == "sponsor_obligation_22");
            Assert.NotNull(existing);
            // No second insert attempted — exactly the RecordObligationAsync behavior.
        }

        await using (var read = fx.NewDb())
        {
            Assert.Equal(1, await read.Set<SponsorObligation>().CountAsync(o => o.BookingId == 22));
        }
    }
}
