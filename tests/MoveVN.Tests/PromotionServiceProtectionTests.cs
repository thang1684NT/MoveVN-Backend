using MoveVN.Application.Common.Errors;
using MoveVN.Application.Common.Exceptions;
using MoveVN.Application.Modules.Promotions.DTOs;
using MoveVN.Application.Modules.Promotions.Interfaces;
using MoveVN.Application.Modules.Promotions.Services;
using MoveVN.Domain.Entities;

namespace MoveVN.Tests;

// D9 protection: promotions with usage must keep their financial snapshot.
// Uses an in-memory fake repository; no production behavior besides the
// guard under test is involved.
public class PromotionServiceProtectionTests
{
    private sealed class FakePromotionRepository : IPromotionRepository
    {
        public Promotion? Stored;
        public bool Removed;

        public Task<Promotion?> GetByIdAsync(long id, CancellationToken ct = default)
            => Task.FromResult(Stored?.Id == id ? Stored : null);
        public Task<List<Promotion>> GetByIdsAsync(IEnumerable<long> ids, CancellationToken ct = default)
            => throw new NotSupportedException();
        public Task<Promotion?> GetByCodeAsync(string code, CancellationToken ct = default)
            => throw new NotSupportedException();
        public Task<List<Promotion>> GetListAsync(string? keyword, bool? isActive, int page, int pageSize, CancellationToken ct = default)
            => throw new NotSupportedException();
        public Task<int> GetListCountAsync(string? keyword, bool? isActive, CancellationToken ct = default)
            => throw new NotSupportedException();
        public Task<List<Promotion>> GetActivePromotionsAsync(DateTime now, CancellationToken ct = default)
            => throw new NotSupportedException();
        public Task AddAsync(Promotion entity, CancellationToken ct = default)
            => throw new NotSupportedException();
        public void Update(Promotion entity) { Stored = entity; }
        public void Remove(Promotion entity) { Removed = true; }
        public Task<int> SaveChangesAsync(CancellationToken ct = default) => Task.FromResult(1);
        public Task<List<PromotionUsage>> GetUsagesAsync(long promotionId, CancellationToken ct = default)
            => throw new NotSupportedException();
        public Task<List<PromotionUsage>> GetUsagesByBookingAsync(long bookingId, CancellationToken ct = default)
            => throw new NotSupportedException();
        public Task AddUsageAsync(PromotionUsage usage, CancellationToken ct = default)
            => throw new NotSupportedException();
        public Task<bool> TryConsumeUsageAsync(long promotionId, CancellationToken ct = default)
        {
            if (Stored is null || Stored.Id != promotionId || Stored.UsageCount >= Stored.MaxUsageCount)
                return Task.FromResult(false);
            Stored.UsageCount++;
            return Task.FromResult(true);
        }
        public Task<int> CountActiveUsagesByUserAsync(long promotionId, long userId, CancellationToken ct = default)
            => Task.FromResult(0);
        public Task<int> CountLrtnForCustomerSinceAsync(long customerId, DateTime since, CancellationToken ct = default)
            => Task.FromResult(0);
        public Task<Vehicle?> GetVehicleByIdAsync(long id, CancellationToken ct = default)
            => throw new NotSupportedException();
        public Task<List<Promotion>> GetPendingForOwnerAsync(long ownerId, CancellationToken ct = default)
            => throw new NotSupportedException();
        public Task<List<Promotion>> GetMyPromotionsAsync(long ownerId, CancellationToken ct = default)
            => throw new NotSupportedException();
    }

    private static (PromotionService Service, FakePromotionRepository Repo) CreateService(Promotion promo)
    {
        var repo = new FakePromotionRepository { Stored = promo };
        return (new PromotionService(repo), repo);
    }

    private static Promotion NewPromo(long id = 1, int usageCount = 0) => new()
    {
        Id = id,
        Code = "TEST",
        Name = "Test",
        DiscountType = "Fixed",
        DiscountValue = 200_000m,
        VehicleType = "All",
        WhoBears = "Owner",
        StartAt = DateTime.UtcNow.AddDays(-1),
        MaxUsageCount = 100,
        UsageCount = usageCount,
        IsActive = true,
        ApprovalStatus = "Approved",
        CreatedByRole = "Admin",
    };

    [Fact]
    public async Task Update_FinancialField_OnUsedPromo_IsBlocked()
    {
        var (svc, _) = CreateService(NewPromo(usageCount: 3));

        // D9 policy lock intentionally raises the dedicated error code so the UI can
        // explain "create a new code" instead of a generic validation message.
        var ex = await Assert.ThrowsAsync<AppException>(() =>
            svc.UpdateAsync(1, new UpdatePromotionRequest { DiscountValue = 100_000m }, CancellationToken.None));
        Assert.Equal(ErrorCode.PROMO_POLICY_LOCKED, ex.ErrorCode);
    }

    [Fact]
    public async Task Update_SponsorType_OnUsedPromo_IsBlocked()
    {
        var (svc, _) = CreateService(NewPromo(usageCount: 1));

        var ex = await Assert.ThrowsAsync<AppException>(() =>
            svc.UpdateAsync(1, new UpdatePromotionRequest { WhoBears = "Shared", OwnerBearsPercent = 50m }, CancellationToken.None));
        Assert.Equal(ErrorCode.PROMO_POLICY_LOCKED, ex.ErrorCode);
    }

    [Fact]
    public async Task Update_NameOnly_OnUsedPromo_IsAllowed()
    {
        var (svc, repo) = CreateService(NewPromo(usageCount: 2));

        var result = await svc.UpdateAsync(1, new UpdatePromotionRequest { Name = "New name" }, CancellationToken.None);

        Assert.Equal("New name", result.Name);
        Assert.Equal("New name", repo.Stored!.Name);
    }

    [Fact]
    public async Task Update_FinancialField_OnUnusedPromo_IsAllowed()
    {
        var (svc, _) = CreateService(NewPromo(usageCount: 0));

        var result = await svc.UpdateAsync(1, new UpdatePromotionRequest { DiscountValue = 100_000m }, CancellationToken.None);

        Assert.Equal(100_000m, result.DiscountValue);
    }

    [Fact]
    public async Task Delete_UsedPromo_IsBlocked()
    {
        var (svc, repo) = CreateService(NewPromo(usageCount: 5));

        await Assert.ThrowsAsync<ValidationException>(() =>
            svc.DeleteAsync(1, CancellationToken.None));
        Assert.False(repo.Removed);
    }

    [Fact]
    public async Task Delete_UnusedPromo_IsAllowed()
    {
        var (svc, repo) = CreateService(NewPromo(usageCount: 0));

        Assert.True(await svc.DeleteAsync(1, CancellationToken.None));
        Assert.True(repo.Removed);
    }

    [Fact]
    public async Task ToggleActive_UsedPromo_IsAllowed()
    {
        var (svc, _) = CreateService(NewPromo(usageCount: 4));

        Assert.False(await svc.ToggleActiveAsync(1, CancellationToken.None));
    }
}
