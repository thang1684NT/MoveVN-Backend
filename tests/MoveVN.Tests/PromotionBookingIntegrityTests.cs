using FluentAssertions;
using Microsoft.Data.Sqlite;
using Microsoft.EntityFrameworkCore;
using MoveVN.Application.Modules.Bookings.Services;
using MoveVN.Application.Modules.DynamicPricing.DTOs;
using MoveVN.Application.Modules.DynamicPricing.Interfaces;
using MoveVN.Application.Modules.Promotions.DTOs;
using MoveVN.Application.Modules.Promotions.Interfaces;
using MoveVN.Application.Modules.Promotions.Services;
using MoveVN.Application.Modules.SystemConfigs.DTOs;
using MoveVN.Application.Modules.SystemConfigs.Interfaces;
using MoveVN.Domain.Entities;
using MoveVN.Domain.Enums;
using MoveVN.Infrastructure.Persistence;
using MoveVN.Infrastructure.Persistence.Repositories;
using MoveVN.Infrastructure.Persistence.Repositories.Bookings;

namespace MoveVN.Tests;

/// <summary>
/// Regression coverage for the voucher/financial hardening:
/// history-preserving quota release, atomic quota consumption, server-side
/// preview pricing, the optional per-customer cap, and the single cancellation
/// finalizer (quota + sponsor reversal in one place).
/// </summary>
public class PromotionBookingIntegrityTests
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

    private static Promotion Promo(int maxUsage = 10, int usage = 0, string whoBears = "Owner") => new()
    {
        Id = 1,
        Code = "TEST",
        Name = "Test voucher",
        DiscountType = "Fixed",
        DiscountValue = 200_000m,
        VehicleType = "All",
        WhoBears = whoBears,
        StartAt = DateTime.UtcNow.AddDays(-1),
        MaxUsageCount = maxUsage,
        UsageCount = usage,
        IsActive = true,
        ApprovalStatus = "Approved",
        CreatedByRole = "Admin",
    };

    // ---- release: history preserved, quota returned once, wallet claim reusable ----

    [Fact]
    public async Task ReturnPromotionUsage_OnRelationalStore_KeepsHistoryAndResetsClaim()
    {
        var (ctx, conn) = await CreateDbAsync();
        await using var _ = conn;

        ctx.Promotions.Add(Promo(maxUsage: 10, usage: 3));
        ctx.PromotionUsages.Add(new PromotionUsage
        {
            PromotionId = 1,
            BookingId = 42,
            UserId = 9,
            DiscountAmount = 200_000m,
            SystemPaidAmount = 0m,
            OwnerPaidAmount = 200_000m,
        });
        ctx.VoucherClaims.Add(new VoucherClaim
        {
            CustomerId = 9,
            PromotionId = 1,
            UsedAt = DateTime.UtcNow,
            BookingId = 42,
            IsLegacyClaim = true,
        });
        await ctx.SaveChangesAsync();

        var repo = new BookingRepository(ctx);
        await repo.ReturnPromotionUsageAsync(42);
        await ctx.SaveChangesAsync();
        ctx.ChangeTracker.Clear();

        // UsageCount decremented exactly once, the row survives for reconciliation.
        (await ctx.Promotions.AsNoTracking().SingleAsync()).UsageCount.Should().Be(2);
        var usage = await ctx.PromotionUsages.AsNoTracking().SingleAsync();
        usage.IsReleased.Should().BeTrue();
        usage.ReleasedAt.Should().NotBeNull();
        usage.ReleaseReason.Should().NotBeNullOrWhiteSpace();

        // The wallet voucher is usable again for the same customer.
        var claim = await ctx.VoucherClaims.AsNoTracking().SingleAsync();
        claim.UsedAt.Should().BeNull();
        claim.BookingId.Should().BeNull();

        // Retry (double-cancel / job retry) must be a no-op, not a second decrement.
        await repo.ReturnPromotionUsageAsync(42);
        await ctx.SaveChangesAsync();
        ctx.ChangeTracker.Clear();
        (await ctx.Promotions.AsNoTracking().SingleAsync()).UsageCount.Should().Be(2);
    }

    [Fact]
    public async Task ReturnPromotionUsage_DecrementsOnlyRowsReleasedByThisCall()
    {
        var (ctx, conn) = await CreateDbAsync();
        await using var _ = conn;

        // One row was already released by an earlier partial attempt; only the
        // remaining row may be subtracted from UsageCount (5 -> 4, never 5 -> 3).
        ctx.Promotions.Add(Promo(maxUsage: 10, usage: 5));
        ctx.PromotionUsages.Add(new PromotionUsage
        {
            PromotionId = 1,
            BookingId = 43,
            UserId = 9,
            DiscountAmount = 200_000m,
            OwnerPaidAmount = 200_000m,
            IsReleased = true,
            ReleasedAt = DateTime.UtcNow,
            ReleaseReason = "previous attempt",
        });
        ctx.PromotionUsages.Add(new PromotionUsage
        {
            PromotionId = 1,
            BookingId = 43,
            UserId = 9,
            DiscountAmount = 200_000m,
            OwnerPaidAmount = 200_000m,
        });
        await ctx.SaveChangesAsync();

        var repo = new BookingRepository(ctx);
        await repo.ReturnPromotionUsageAsync(43);
        await ctx.SaveChangesAsync();
        ctx.ChangeTracker.Clear();

        (await ctx.Promotions.AsNoTracking().SingleAsync()).UsageCount.Should().Be(4);
        (await ctx.PromotionUsages.AsNoTracking().CountAsync(u => u.IsReleased)).Should().Be(2);
    }

    [Fact]
    public async Task ReturnPromotionUsage_RetryResetsClaimEvenWhenQuotaAlreadyReleased()
    {
        var (ctx, conn) = await CreateDbAsync();
        await using var _ = conn;

        // Crash window: the usage row was released but the claim reset did not
        // happen. The retry releases zero rows yet must still repair the claim.
        ctx.Promotions.Add(Promo(maxUsage: 10, usage: 2));
        ctx.PromotionUsages.Add(new PromotionUsage
        {
            PromotionId = 1,
            BookingId = 44,
            UserId = 9,
            DiscountAmount = 200_000m,
            OwnerPaidAmount = 200_000m,
            IsReleased = true,
            ReleasedAt = DateTime.UtcNow,
            ReleaseReason = "first attempt",
        });
        ctx.VoucherClaims.Add(new VoucherClaim
        {
            CustomerId = 9,
            PromotionId = 1,
            UsedAt = DateTime.UtcNow,
            BookingId = 44,
            IsLegacyClaim = true,
        });
        await ctx.SaveChangesAsync();

        var repo = new BookingRepository(ctx);
        await repo.ReturnPromotionUsageAsync(44);
        await ctx.SaveChangesAsync();
        ctx.ChangeTracker.Clear();

        (await ctx.Promotions.AsNoTracking().SingleAsync()).UsageCount.Should().Be(2);
        var claim = await ctx.VoucherClaims.AsNoTracking().SingleAsync();
        claim.UsedAt.Should().BeNull();
        claim.BookingId.Should().BeNull();
    }

    // ---- consumption: the quota guard is atomic and stops at MaxUsageCount ----

    [Fact]
    public async Task TryConsumeUsage_OnRelationalStore_StopsAtQuota()
    {
        var (ctx, conn) = await CreateDbAsync();
        await using var _ = conn;

        ctx.Promotions.Add(Promo(maxUsage: 1, usage: 0));
        await ctx.SaveChangesAsync();
        var repo = new PromotionRepository(ctx);

        (await repo.TryConsumeUsageAsync(1)).Should().BeTrue();
        (await repo.TryConsumeUsageAsync(1)).Should().BeFalse();

        ctx.ChangeTracker.Clear();
        (await ctx.Promotions.AsNoTracking().SingleAsync()).UsageCount.Should().Be(1);
    }

    // ---- preview: price comes from the server when dates are supplied ----

    [Fact]
    public async Task Validate_WithDates_IgnoresClientTotalAndUsesServerPrice()
    {
        var promo = Promo();
        var repo = new FakeRepo(promo);
        var pricing = new StubPricing(totalDynamicPrice: 1_000_000m, rentalDays: 7);
        var svc = new PromotionService(repo, pricing);

        var res = await svc.ValidateAndCalculateAsync(new ApplyPromotionRequest
        {
            Code = "TEST",
            VehicleId = 10,
            // Deliberately absurd client price: must not influence the result.
            TotalAmount = 1m,
            StartDate = new DateTime(2026, 11, 1, 8, 0, 0, DateTimeKind.Utc),
            EndDate = new DateTime(2026, 11, 8, 8, 0, 0, DateTimeKind.Utc),
        }, customerId: 3, CancellationToken.None);

        res.Success.Should().BeTrue();
        res.PricedByServer.Should().BeTrue();
        // 7 days -> 15% long-rental tier.
        res.RentalAmount.Should().Be(850_000m);
        res.DiscountAmount.Should().Be(200_000m);
        res.FinalAmount.Should().Be(650_000m);
    }

    [Fact]
    public async Task Validate_WithoutDates_IsRejected()
    {
        // Regression: preview must never trust a client-supplied TotalAmount. Without
        // a vehicle rental window it cannot be priced server-side, so it is rejected.
        var svc = new PromotionService(new FakeRepo(Promo()), new StubPricing(300_000m, 1));

        var res = await svc.ValidateAndCalculateAsync(new ApplyPromotionRequest
        {
            Code = "TEST",
            VehicleId = 10,
            TotalAmount = 300_000m,
        }, customerId: 3, CancellationToken.None);

        res.Success.Should().BeFalse();
        res.Message.Should().Contain("thời gian thuê");
    }

    // ---- optional per-customer cap (0 = unlimited, so default behaviour is unchanged) ----

    [Fact]
    public async Task Validate_PerCustomerCapReached_IsRejected()
    {
        var repo = new FakeRepo(Promo(), usagesForCustomer: 1);
        var svc = new PromotionService(
            repo,
            pricingService: new StubPricing(300_000m, 1),
            systemConfigService: new StubConfig(new Dictionary<string, string>
            {
                [SystemConfigKeys.PromotionMaxUsesPerCustomer] = "1",
            }));

        var res = await svc.ValidateAndCalculateAsync(new ApplyPromotionRequest
        {
            Code = "TEST",
            VehicleId = 10,
            StartDate = new DateTime(2026, 11, 1, 8, 0, 0, DateTimeKind.Utc),
            EndDate = new DateTime(2026, 11, 2, 8, 0, 0, DateTimeKind.Utc),
        }, customerId: 3, CancellationToken.None);

        res.Success.Should().BeFalse();
        res.Message.Should().Contain("hết số lượt");
    }

    [Fact]
    public async Task Validate_PerCustomerCapUnlimited_IsAccepted()
    {
        var repo = new FakeRepo(Promo(), usagesForCustomer: 5);
        var svc = new PromotionService(
            repo,
            pricingService: new StubPricing(300_000m, 1),
            systemConfigService: new StubConfig(new Dictionary<string, string>
            {
                [SystemConfigKeys.PromotionMaxUsesPerCustomer] = "0",
            }));

        var res = await svc.ValidateAndCalculateAsync(new ApplyPromotionRequest
        {
            Code = "TEST",
            VehicleId = 10,
            StartDate = new DateTime(2026, 11, 1, 8, 0, 0, DateTimeKind.Utc),
            EndDate = new DateTime(2026, 11, 2, 8, 0, 0, DateTimeKind.Utc),
        }, customerId: 3, CancellationToken.None);

        res.Success.Should().BeTrue();
    }

    // ---- cancellation finalizer: quota return AND sponsor reversal ----

    [Fact]
    public async Task Finalizer_ReturnsQuotaAndReversesSponsorInOneCall()
    {
        var (ctx, conn) = await CreateDbAsync();
        await using var _ = conn;

        ctx.Promotions.Add(Promo(maxUsage: 10, usage: 1, whoBears: "System"));
        ctx.PromotionUsages.Add(new PromotionUsage
        {
            PromotionId = 1,
            BookingId = 77,
            UserId = 9,
            DiscountAmount = 200_000m,
            SystemPaidAmount = 200_000m,
            OwnerPaidAmount = 0m,
        });
        await ctx.SaveChangesAsync();

        var obligation = SponsorObligationLifecycle.CreateObligation(
            77, 1, SponsorType.System, 200_000m, 200_000m, "ob_77");
        var obligationRepo = new SponsorObligationRepository(ctx);
        await obligationRepo.AddAsync(obligation);
        await obligationRepo.SaveChangesAsync();

        var budgetRepo = new SponsorBudgetRepository(ctx);
        await budgetRepo.TryReserveAsync(Period, 1_000_000m, 200_000m, 7, 77, "sponsor_budget_77");
        (await budgetRepo.GetCommittedAsync(Period)).Should().Be(200_000m);

        await BookingCancellationFinalizer.FinalizeAsync(
            new BookingRepository(ctx),
            new SponsorReversalService(obligationRepo, budgetRepo),
            77,
            "Booking rejected");

        ctx.ChangeTracker.Clear();
        (await ctx.Promotions.AsNoTracking().SingleAsync()).UsageCount.Should().Be(0);
        var stored = (await new SponsorObligationRepository(ctx).GetByBookingAsync(77)).Single();
        stored.Status.Should().Be(SponsorObligationStatus.Cancelled);
        (await budgetRepo.GetCommittedAsync(Period)).Should().Be(0m);
    }

    // ---- test doubles ----

    private sealed class FakeRepo(Promotion promo, int usagesForCustomer = 0) : IPromotionRepository
    {
        public Task<Promotion?> GetByIdAsync(long id, CancellationToken ct = default)
            => Task.FromResult(promo.Id == id ? promo : null);

        public Task<List<Promotion>> GetByIdsAsync(IEnumerable<long> ids, CancellationToken ct = default)
            => throw new NotSupportedException();

        public Task<Promotion?> GetByCodeAsync(string code, CancellationToken ct = default)
            => Task.FromResult(string.Equals(promo.Code, code, StringComparison.OrdinalIgnoreCase) ? promo : null);

        public Task<List<Promotion>> GetListAsync(string? keyword, bool? isActive, int page, int pageSize, CancellationToken ct = default)
            => throw new NotSupportedException();

        public Task<int> GetListCountAsync(string? keyword, bool? isActive, CancellationToken ct = default)
            => throw new NotSupportedException();

        public Task<List<Promotion>> GetActivePromotionsAsync(DateTime now, CancellationToken ct = default)
            => throw new NotSupportedException();

        public Task AddAsync(Promotion entity, CancellationToken ct = default) => throw new NotSupportedException();

        public void Update(Promotion entity) { }

        public void Remove(Promotion entity) { }

        public Task<int> SaveChangesAsync(CancellationToken ct = default) => Task.FromResult(1);

        public Task<List<PromotionUsage>> GetUsagesAsync(long promotionId, CancellationToken ct = default)
            => Task.FromResult(new List<PromotionUsage>());

        public Task<List<PromotionUsage>> GetUsagesByBookingAsync(long bookingId, CancellationToken ct = default)
            => throw new NotSupportedException();

        public Task AddUsageAsync(PromotionUsage usage, CancellationToken ct = default)
            => throw new NotSupportedException();

        public Task<bool> TryConsumeUsageAsync(long promotionId, CancellationToken ct = default)
            => throw new NotSupportedException();

        public Task<int> CountActiveUsagesByUserAsync(long promotionId, long userId, CancellationToken ct = default)
            => Task.FromResult(usagesForCustomer);

        public Task<int> CountLrtnForCustomerSinceAsync(long customerId, DateTime since, CancellationToken ct = default)
            => Task.FromResult(0);

        public Task<Vehicle?> GetVehicleByIdAsync(long id, CancellationToken ct = default)
            => throw new NotSupportedException();

        public Task<List<Promotion>> GetPendingForOwnerAsync(long ownerId, CancellationToken ct = default)
            => throw new NotSupportedException();

        public Task<List<Promotion>> GetMyPromotionsAsync(long ownerId, CancellationToken ct = default)
            => throw new NotSupportedException();
    }

    private sealed class StubPricing(decimal totalDynamicPrice, int rentalDays) : IDynamicPricingService
    {
        public Task<PricingQuoteResponse> CreateQuoteAsync(
            long vehicleId,
            DateTime startDateTime,
            DateTime endDateTime,
            bool persistQuote = true,
            CancellationToken cancellationToken = default)
            => Task.FromResult(new PricingQuoteResponse
            {
                QuoteId = "quote-test",
                VehicleId = vehicleId,
                StartDateTime = startDateTime,
                EndDateTime = endDateTime,
                TotalDynamicPrice = totalDynamicPrice,
                RentalDays = rentalDays,
            });

        public Task<IReadOnlyDictionary<long, PricingQuoteResponse>> CreateQuotesBulkAsync(
            IReadOnlyCollection<long> vehicleIds,
            DateTime startDateTime,
            DateTime endDateTime,
            CancellationToken cancellationToken = default)
            => throw new NotSupportedException();

        public Task<PricingQuoteResponse?> GetQuoteAsync(string quoteId, CancellationToken cancellationToken = default)
            => throw new NotSupportedException();

        public Task InvalidateAsync(long vehicleId, int? areaId, string vehicleType, DateTime startDateTime, DateTime endDateTime, CancellationToken cancellationToken = default)
            => Task.CompletedTask;
    }

    private sealed class StubConfig(Dictionary<string, string> values) : ISystemConfigService
    {
        public Task<IReadOnlyList<SystemConfigResponse>> GetAllAsync(CancellationToken cancellationToken = default)
            => throw new NotSupportedException();

        public Task<IReadOnlyList<SystemConfigResponse>> UpdateAsync(UpdateSystemConfigRequest request, long? updatedBy, CancellationToken cancellationToken = default)
            => throw new NotSupportedException();

        public Task<string> GetStringAsync(string key, string fallback, CancellationToken cancellationToken = default)
            => Task.FromResult(values.TryGetValue(key, out var v) ? v : fallback);

        public Task<int> GetIntAsync(string key, int fallback, CancellationToken cancellationToken = default)
            => Task.FromResult(values.TryGetValue(key, out var v) && int.TryParse(v, out var parsed) ? parsed : fallback);

        public Task<decimal> GetDecimalAsync(string key, decimal fallback, CancellationToken cancellationToken = default)
            => Task.FromResult(values.TryGetValue(key, out var v) && decimal.TryParse(v, out var parsed) ? parsed : fallback);

        public Task<bool> GetBoolAsync(string key, bool fallback, CancellationToken cancellationToken = default)
            => Task.FromResult(values.TryGetValue(key, out var v) && bool.TryParse(v, out var parsed) ? parsed : fallback);
    }
}
