using Microsoft.Data.Sqlite;
using Microsoft.EntityFrameworkCore;
using MoveVN.Application.Modules.Promotions.Interfaces;
using MoveVN.Application.Modules.Promotions.Services;
using MoveVN.Domain.Entities;
using MoveVN.Infrastructure.Persistence;
using MoveVN.Infrastructure.Persistence.Repositories;

namespace MoveVN.Tests;

// Persistence tests for SponsorObligation (D5 groundwork, unwired from live flows).
// Unique-constraint verification runs on Sqlite — a real relational provider that
// enforces UNIQUE indexes (unlike the InMemory provider). No mocks are used for
// constraint claims. A model-metadata test additionally pins the Npgsql mapping
// (table, unique index, money precision) without needing a live database.
public class SponsorObligationPersistenceTests
{
    private sealed class SponsorsOnlyContext(DbContextOptions<AppDbContext> options) : AppDbContext(options)
    {
        protected override void OnModelCreating(ModelBuilder builder)
        {
            base.OnModelCreating(builder);
            foreach (var entity in builder.Model.GetEntityTypes().ToArray())
                if (entity.ClrType != typeof(SponsorObligation))
                    builder.Ignore(entity.ClrType);
        }
    }

    private sealed class UnusedPromoRepository : IPromotionRepository
    {
        public Task<Promotion?> GetByIdAsync(long id, CancellationToken ct = default) => throw new NotSupportedException();
        public Task<List<Promotion>> GetByIdsAsync(IEnumerable<long> ids, CancellationToken ct = default) => throw new NotSupportedException();
        public Task<Promotion?> GetByCodeAsync(string code, CancellationToken ct = default) => throw new NotSupportedException();
        public Task<List<Promotion>> GetListAsync(string? keyword, bool? isActive, int page, int pageSize, CancellationToken ct = default) => throw new NotSupportedException();
        public Task<int> GetListCountAsync(string? keyword, bool? isActive, CancellationToken ct = default) => throw new NotSupportedException();
        public Task<List<Promotion>> GetActivePromotionsAsync(DateTime now, CancellationToken ct = default) => throw new NotSupportedException();
        public Task AddAsync(Promotion entity, CancellationToken ct = default) => throw new NotSupportedException();
        public void Update(Promotion entity) => throw new NotSupportedException();
        public void Remove(Promotion entity) => throw new NotSupportedException();
        public Task<int> SaveChangesAsync(CancellationToken ct = default) => throw new NotSupportedException();
        public Task<List<PromotionUsage>> GetUsagesAsync(long promotionId, CancellationToken ct = default) => throw new NotSupportedException();
        public Task<List<PromotionUsage>> GetUsagesByBookingAsync(long bookingId, CancellationToken ct = default) => throw new NotSupportedException();
        public Task AddUsageAsync(PromotionUsage usage, CancellationToken ct = default) => throw new NotSupportedException();
        public Task<bool> TryConsumeUsageAsync(long promotionId, CancellationToken ct = default) => throw new NotSupportedException();
        public Task<int> CountActiveUsagesByUserAsync(long promotionId, long userId, CancellationToken ct = default) => throw new NotSupportedException();
        public Task<int> CountLrtnForCustomerSinceAsync(long customerId, DateTime since, CancellationToken ct = default) => throw new NotSupportedException();
        public Task<Vehicle?> GetVehicleByIdAsync(long id, CancellationToken ct = default) => throw new NotSupportedException();
        public Task<List<Promotion>> GetPendingForOwnerAsync(long ownerId, CancellationToken ct = default) => throw new NotSupportedException();
        public Task<List<Promotion>> GetMyPromotionsAsync(long ownerId, CancellationToken ct = default) => throw new NotSupportedException();
    }

    private sealed class UnusedPaymentRepository : MoveVN.Application.Modules.Payments.Interfaces.IPaymentRepository
    {
        public Task<Payment?> GetByIdAsync(long id, CancellationToken cancellationToken = default) => throw new NotSupportedException();
        public Task<IReadOnlyList<Payment>> FindAsync(System.Linq.Expressions.Expression<Func<Payment, bool>> predicate, CancellationToken cancellationToken = default) => throw new NotSupportedException();
        public Task AddAsync(Payment payment, CancellationToken cancellationToken = default) => throw new NotSupportedException();
        public void Update(Payment payment) => throw new NotSupportedException();
    }

    private sealed class Fixture : IAsyncDisposable
    {
        private readonly SqliteConnection _connection = new("Data Source=:memory:");
        public AppDbContext Db { get; private set; } = null!;
        public ISponsorObligationRepository Repo => new SponsorObligationRepository(Db);
        public ISponsorObligationService Service => new SponsorObligationService(Repo, new UnusedPromoRepository(), new UnusedPaymentRepository());

        public static async Task<Fixture> CreateAsync()
        {
            var fx = new Fixture();
            await fx._connection.OpenAsync();
            fx.Db = new SponsorsOnlyContext(new DbContextOptionsBuilder<AppDbContext>().UseSqlite(fx._connection).Options);
            await fx.Db.Database.EnsureCreatedAsync();
            return fx;
        }

        public async ValueTask DisposeAsync()
        {
            await Db.DisposeAsync();
            await _connection.DisposeAsync();
        }
    }

    [Fact]
    public async Task Repository_RoundTrips_AllFields()
    {
        await using var fx = await Fixture.CreateAsync();

        var created = await fx.Service.RecordObligationAsync(101, 7, "Shared", 200_000m, 100_000m, "sponsor_101");
        Assert.True(created.Id > 0);

        var byKey = await fx.Repo.GetByIdempotencyKeyAsync("sponsor_101");
        Assert.NotNull(byKey);
        Assert.Equal("Shared", byKey!.SponsorType);
        Assert.Equal(200_000m, byKey.DiscountAmount);
        Assert.Equal(100_000m, byKey.OwnerShare);
        Assert.Equal(100_000m, byKey.ObligatedAmount);
        Assert.Equal(0m, byKey.PaidAmount);
        Assert.Equal("Pending", byKey.Status);

        var byBooking = await fx.Repo.GetByBookingAsync(101);
        Assert.Single(byBooking);
    }

    [Fact]
    public async Task DuplicateIdempotencyKey_IsRejectedByDatabase()
    {
        await using var fx = await Fixture.CreateAsync();
        await fx.Service.RecordObligationAsync(101, 7, "System", 200_000m, 200_000m, "sponsor_dup");

        // Bypass the friendly pre-check to prove the UNIQUE backstop itself fires.
        await fx.Repo.AddAsync(new SponsorObligation
        {
            BookingId = 102,
            PromotionId = 7,
            SponsorType = "System",
            DiscountAmount = 200_000m,
            OwnerShare = 0m,
            ObligatedAmount = 200_000m,
            Status = "Pending",
            IdempotencyKey = "sponsor_dup",
        });

        await Assert.ThrowsAsync<DbUpdateException>(() => fx.Repo.SaveChangesAsync());
    }

    [Fact]
    public async Task Service_PreCheck_RejectsDuplicate_WithoutDbWrite()
    {
        await using var fx = await Fixture.CreateAsync();
        await fx.Service.RecordObligationAsync(101, 7, "System", 200_000m, 200_000m, "sponsor_pre");

        var ex = await Assert.ThrowsAsync<MoveVN.Application.Common.Exceptions.ValidationException>(() =>
            fx.Service.RecordObligationAsync(101, 7, "System", 200_000m, 200_000m, "sponsor_pre"));
        Assert.Contains(ex.Errors, e => e.Contains("trùng idempotency key"));
    }

    [Fact]
    public async Task SameBooking_DifferentKeys_AreAllowed()
    {
        // Documents current scope: per-booking uniqueness is NOT enforced
        // (multi-promo policy undecided). Only the idempotency key is unique.
        await using var fx = await Fixture.CreateAsync();
        await fx.Service.RecordObligationAsync(101, 7, "System", 200_000m, 200_000m, "sponsor_a");
        await fx.Service.RecordObligationAsync(101, 7, "System", 200_000m, 200_000m, "sponsor_b");

        Assert.Equal(2, (await fx.Repo.GetByBookingAsync(101)).Count);
    }

    [Fact]
    public void Model_MapsTable_UniqueKey_AndMoneyPrecision()
    {
        using var db = new AppDbContext(new DbContextOptionsBuilder<AppDbContext>()
            .UseNpgsql("Host=127.0.0.1;Port=1;Database=offline;Username=offline").Options);

        var entity = db.Model.FindEntityType(typeof(SponsorObligation));
        Assert.NotNull(entity);
        Assert.Equal("sponsor_obligations", entity!.GetTableName());

        var unique = entity.GetIndexes().SingleOrDefault(i => i.IsUnique);
        Assert.NotNull(unique);
        Assert.Equal(["IdempotencyKey"], unique!.Properties.Select(p => p.Name));

        foreach (var money in new[] { "DiscountAmount", "OwnerShare", "ObligatedAmount", "EligibleAmount", "PaidAmount", "CancelledAmount" })
        {
            var prop = entity.FindProperty(money);
            Assert.NotNull(prop);
            Assert.Equal("numeric(18,0)", prop!.GetColumnType());
        }
    }
}
