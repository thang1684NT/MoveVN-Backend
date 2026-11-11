using MoveVN.Application.Modules.Promotions.DTOs;
using MoveVN.Application.Modules.Promotions.Interfaces;
using MoveVN.Application.Modules.Promotions.Services;
using MoveVN.Domain.Entities;

namespace MoveVN.Tests;

// F1 read-only attribution summary: sums of PromotionUsage annotations.
// Asserts aggregation only — never cash movement.
public class SponsorAttributionSummaryTests
{
    private sealed class FakePromotionRepository : IPromotionRepository
    {
        public List<PromotionUsage> Usages = [];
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
        public Task<List<PromotionUsage>> GetUsagesAsync(long promotionId, CancellationToken ct = default)
            => Task.FromResult(Usages.Where(u => u.PromotionId == promotionId).ToList());
        public Task<List<PromotionUsage>> GetUsagesByBookingAsync(long bookingId, CancellationToken ct = default)
            => Task.FromResult(Usages.Where(u => u.BookingId == bookingId).ToList());
        public Task AddUsageAsync(PromotionUsage usage, CancellationToken ct = default) => throw new NotSupportedException();
        public Task<bool> TryConsumeUsageAsync(long promotionId, CancellationToken ct = default) => throw new NotSupportedException();
        public Task<int> CountActiveUsagesByUserAsync(long promotionId, long userId, CancellationToken ct = default)
            => Task.FromResult(Usages.Count(u => u.PromotionId == promotionId && u.UserId == userId && !u.IsReleased));
        public Task<int> CountLrtnForCustomerSinceAsync(long customerId, DateTime since, CancellationToken ct = default) => throw new NotSupportedException();
        public Task<Vehicle?> GetVehicleByIdAsync(long id, CancellationToken ct = default) => throw new NotSupportedException();
        public Task<List<Promotion>> GetPendingForOwnerAsync(long ownerId, CancellationToken ct = default) => throw new NotSupportedException();
        public Task<List<Promotion>> GetMyPromotionsAsync(long ownerId, CancellationToken ct = default) => throw new NotSupportedException();
    }

    [Fact]
    public async Task Summary_AggregatesSharesPerPromotion()
    {
        var repo = new FakePromotionRepository
        {
            Usages =
            [
                new PromotionUsage { PromotionId = 7, BookingId = 101, UserId = 1, DiscountAmount = 200_000m, SystemPaidAmount = 200_000m, OwnerPaidAmount = 0m },
                new PromotionUsage { PromotionId = 7, BookingId = 102, UserId = 2, DiscountAmount = 200_000m, SystemPaidAmount = 100_000m, OwnerPaidAmount = 100_000m },
                new PromotionUsage { PromotionId = 8, BookingId = 103, UserId = 3, DiscountAmount = 50_000m, SystemPaidAmount = 0m, OwnerPaidAmount = 50_000m },
            ],
        };
        var svc = new PromotionService(repo);

        SponsorAttributionSummary summary = await svc.GetSponsorAttributionSummaryAsync(7, CancellationToken.None);

        Assert.Equal(7L, summary.PromotionId);
        Assert.Equal(2, summary.UsageCount);
        Assert.Equal(2, summary.BookingCount);
        Assert.Equal(400_000m, summary.TotalDiscountAmount);
        Assert.Equal(300_000m, summary.TotalSystemShare);
        Assert.Equal(100_000m, summary.TotalOwnerShare);
    }

    [Fact]
    public async Task Summary_NoUsage_ReturnsZeros()
    {
        var svc = new PromotionService(new FakePromotionRepository());

        var summary = await svc.GetSponsorAttributionSummaryAsync(99, CancellationToken.None);

        Assert.Equal(0, summary.UsageCount);
        Assert.Equal(0m, summary.TotalDiscountAmount);
    }
}
