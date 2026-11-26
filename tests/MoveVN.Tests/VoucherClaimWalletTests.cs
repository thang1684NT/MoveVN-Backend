using MoveVN.Application.Common.Exceptions;
using MoveVN.Application.Modules.Promotions.Interfaces;
using MoveVN.Application.Modules.Promotions.Services;
using MoveVN.Application.Modules.VoucherClaims.Interfaces;
using MoveVN.Application.Modules.VoucherClaims.Services;
using MoveVN.Domain.Entities;

namespace MoveVN.Tests;

// Wallet contract: a voucher is "claimed AND still valid" for the wallet list,
// while expired-unused claims stay in the payload for the History page. An owner
// rejecting/withdrawing the campaign must NOT remove the voucher either — it
// stays usable on vehicles whose owner did opt in.
public class VoucherClaimWalletTests
{
    private sealed class FakeVoucherClaimRepository : IVoucherClaimRepository
    {
        public readonly List<VoucherClaim> Claims = [];
        public readonly List<Promotion> Promotions = [];
        public readonly List<Vehicle> Vehicles = [];
        public int BatchPromotionLoads;

        public Task<List<Promotion>> GetAvailablePromotionsAsync(long customerId, CancellationToken ct = default)
            => Task.FromResult(Promotions);

        public Task<List<VoucherClaim>> GetClaimsByCustomerAsync(long customerId, CancellationToken ct = default)
            => Task.FromResult(Claims.Where(c => c.CustomerId == customerId).ToList());

        public Task<VoucherClaim?> GetClaimAsync(long customerId, long promotionId, CancellationToken ct = default)
            => Task.FromResult(Claims.FirstOrDefault(c => c.CustomerId == customerId && c.PromotionId == promotionId));

        public Task<VoucherClaim?> GetClaimByIdAsync(long claimId, CancellationToken ct = default)
            => Task.FromResult(Claims.FirstOrDefault(c => c.Id == claimId));

        public Task<bool> TryMarkUsedAsync(long claimId, long customerId, long bookingId, DateTime usedAt, CancellationToken ct = default)
        {
            var claim = Claims.FirstOrDefault(c => c.Id == claimId && c.CustomerId == customerId && c.UsedAt is null);
            if (claim is null) return Task.FromResult(false);
            claim.UsedAt = usedAt;
            claim.BookingId = bookingId;
            return Task.FromResult(true);
        }

        public Task AddClaimAsync(VoucherClaim claim, CancellationToken ct = default)
        {
            Claims.Add(claim);
            return Task.CompletedTask;
        }

        public Task<Promotion?> GetPromotionByIdAsync(long id, CancellationToken ct = default)
            => Task.FromResult(Promotions.FirstOrDefault(p => p.Id == id));

        public Task<List<Promotion>> GetPromotionsByIdsAsync(IEnumerable<long> ids, CancellationToken ct = default)
        {
            BatchPromotionLoads++;
            var set = ids.ToHashSet();
            return Task.FromResult(Promotions.Where(p => set.Contains(p.Id)).ToList());
        }

        public Task<Vehicle?> GetVehicleByIdAsync(long id, CancellationToken ct = default)
            => Task.FromResult(Vehicles.FirstOrDefault(v => v.Id == id));

        public Task<int> SaveChangesAsync(CancellationToken ct = default) => Task.FromResult(1);
    }

    private sealed class FakeParticipationRepository : IOwnerPromotionParticipationRepository
    {
        public readonly Dictionary<long, PromotionParticipationCounts> Counts = [];
        public int CountCalls;

        public Task<OwnerPromotionParticipation?> GetAsync(long promotionId, long ownerId, CancellationToken ct = default)
            => Task.FromResult<OwnerPromotionParticipation?>(null);

        public Task<List<OwnerPromotionParticipation>> GetByPromotionsAsync(
            IEnumerable<long> promotionIds, long ownerId, CancellationToken ct = default)
            => Task.FromResult(new List<OwnerPromotionParticipation>());

        public Task<Dictionary<long, PromotionParticipationCounts>> GetCountsAsync(
            IEnumerable<long> promotionIds, CancellationToken ct = default)
        {
            CountCalls++;
            var set = promotionIds.ToHashSet();
            return Task.FromResult(Counts
                .Where(pair => set.Contains(pair.Key))
                .ToDictionary(pair => pair.Key, pair => pair.Value));
        }

        public Task<int> CountLiveUsagesForOwnerAsync(long promotionId, long ownerId, CancellationToken ct = default)
            => Task.FromResult(0);

        public Task<OwnerPromotionParticipation> UpsertAsync(
            long promotionId, long ownerId, string status, DateTime now, CancellationToken ct = default)
            => throw new NotSupportedException();
    }

    private const long CustomerId = 501;

    private static Promotion CreatePromotion(
        long id,
        string whoBears = "Owner",
        long? ownerId = null,
        DateTime? startAt = null,
        DateTime? endAt = null,
        bool isActive = true,
        string approvalStatus = "Approved")
        => new()
        {
            Id = id,
            Code = $"CODE{id}",
            Name = $"Promotion {id}",
            DiscountType = "Fixed",
            DiscountValue = 100_000m,
            VehicleType = "All",
            WhoBears = whoBears,
            OwnerId = ownerId,
            StartAt = startAt ?? DateTime.UtcNow.AddDays(-1),
            EndAt = endAt,
            MaxUsageCount = 100,
            UsageCount = 0,
            IsActive = isActive,
            ApprovalStatus = approvalStatus,
        };

    private static VoucherClaim CreateClaim(long id, long promotionId, DateTime? usedAt = null)
        => new()
        {
            Id = id,
            CustomerId = CustomerId,
            PromotionId = promotionId,
            ClaimedAt = DateTime.UtcNow.AddDays(-2),
            UsedAt = usedAt,
            SnapshotDiscountType = "Fixed",
            SnapshotDiscountValue = 100_000m,
            SnapshotVehicleType = "All",
            SnapshotWhoBears = "Owner",
            SnapshotOwnerBearsPercent = 50m,
            SnapshotStartAt = DateTime.UtcNow.AddDays(-1),
            SnapshotApprovalStatus = "Approved",
            SnapshotIsActive = true,
        };

    private static (VoucherClaimService Service, FakeVoucherClaimRepository Repo, FakeParticipationRepository Participation)
        CreateService()
    {
        var repo = new FakeVoucherClaimRepository();
        var participation = new FakeParticipationRepository();
        return (new VoucherClaimService(repo, participation), repo, participation);
    }

    [Fact]
    public async Task Wallet_keeps_claimed_voucher_that_is_still_valid()
    {
        var (service, repo, _) = CreateService();
        repo.Promotions.Add(CreatePromotion(1, whoBears: "System", endAt: DateTime.UtcNow.AddDays(5)));
        repo.Claims.Add(CreateClaim(10, 1));

        var wallet = await service.GetMyWalletAsync(CustomerId);

        Assert.Single(wallet);
        Assert.Equal(1, wallet[0].PromotionId);
    }

    [Fact]
    public async Task Wallet_keeps_expired_unused_voucher_for_history()
    {
        var (service, repo, _) = CreateService();
        repo.Promotions.Add(CreatePromotion(1, endAt: DateTime.UtcNow.AddHours(-1)));
        repo.Claims.Add(CreateClaim(10, 1));

        var wallet = await service.GetMyWalletAsync(CustomerId);

        Assert.Single(wallet);
        Assert.Equal(1, wallet[0].PromotionId);
        Assert.Null(wallet[0].UsedAt);
    }

    [Fact]
    public async Task Wallet_drops_voucher_that_was_never_claimed()
    {
        var (service, repo, _) = CreateService();
        repo.Promotions.Add(CreatePromotion(1, whoBears: "System", endAt: DateTime.UtcNow.AddDays(5)));
        repo.Promotions.Add(CreatePromotion(2, endAt: DateTime.UtcNow.AddDays(5)));
        repo.Claims.Add(CreateClaim(10, 1));

        var wallet = await service.GetMyWalletAsync(CustomerId);

        Assert.Single(wallet);
        Assert.DoesNotContain(wallet, v => v.PromotionId == 2);
    }

    [Fact]
    public async Task Wallet_keeps_voucher_when_an_owner_rejected_the_campaign()
    {
        var (service, repo, participation) = CreateService();
        repo.Promotions.Add(CreatePromotion(1, whoBears: "Owner", endAt: DateTime.UtcNow.AddDays(5)));
        repo.Claims.Add(CreateClaim(10, 1));
        // One owner rejected, another accepted: the campaign is still usable
        // somewhere, so the voucher must stay and must NOT be globally flagged.
        participation.Counts[1] = new PromotionParticipationCounts(Accepted: 1, Rejected: 1, Withdrawn: 0);

        var wallet = await service.GetMyWalletAsync(CustomerId);

        Assert.Single(wallet);
        Assert.Null(wallet[0].AvailabilityReasonCode);
        Assert.True(wallet[0].RequiresOwnerOptIn);
        Assert.Equal(1, wallet[0].AcceptedOwnerCount);
    }

    [Fact]
    public async Task Wallet_keeps_voucher_when_no_owner_has_joined_yet_but_flags_the_campaign()
    {
        var (service, repo, participation) = CreateService();
        repo.Promotions.Add(CreatePromotion(1, whoBears: "Owner", endAt: DateTime.UtcNow.AddDays(5)));
        repo.Claims.Add(CreateClaim(10, 1));
        participation.Counts[1] = new PromotionParticipationCounts(0, 0, 0);

        var wallet = await service.GetMyWalletAsync(CustomerId);

        Assert.Single(wallet);
        Assert.Equal("NoParticipatingOwner", wallet[0].AvailabilityReasonCode);
        Assert.NotNull(wallet[0].AvailabilityReason);
    }

    [Fact]
    public async Task Wallet_keeps_voucher_when_owners_joined_and_has_no_warning()
    {
        var (service, repo, participation) = CreateService();
        repo.Promotions.Add(CreatePromotion(1, whoBears: "Shared", endAt: DateTime.UtcNow.AddDays(5)));
        repo.Claims.Add(CreateClaim(10, 1));
        participation.Counts[1] = new PromotionParticipationCounts(3, 1, 1);

        var wallet = await service.GetMyWalletAsync(CustomerId);

        Assert.Single(wallet);
        Assert.Null(wallet[0].AvailabilityReasonCode);
        Assert.Equal(3, wallet[0].AcceptedOwnerCount);
    }

    [Fact]
    public async Task Wallet_returns_the_claimed_snapshot_terms_after_promotion_edit()
    {
        var (service, repo, _) = CreateService();
        var promo = CreatePromotion(1, endAt: DateTime.UtcNow.AddDays(5));
        promo.DiscountValue = 10_000m;
        repo.Promotions.Add(promo);
        var claim = CreateClaim(10, 1);
        claim.SnapshotDiscountType = "Percentage";
        claim.SnapshotDiscountValue = 20m;
        repo.Claims.Add(claim);

        var wallet = await service.GetMyWalletAsync(CustomerId);

        Assert.Equal("Percentage", wallet[0].DiscountType);
        Assert.Equal(20m, wallet[0].DiscountValue);
        Assert.Equal(20m, wallet[0].SnapshotDiscountValue);
    }

    [Fact]
    public async Task Wallet_uses_live_pause_state_to_block_an_existing_snapshot()
    {
        var (service, repo, _) = CreateService();
        repo.Promotions.Add(CreatePromotion(1, isActive: false, endAt: DateTime.UtcNow.AddDays(5)));
        repo.Claims.Add(CreateClaim(10, 1));

        var voucher = Assert.Single(await service.GetMyWalletAsync(CustomerId));

        Assert.Equal("Blocked", voucher.Status);
        Assert.Equal("CampaignPaused", voucher.StatusReasonCode);
    }

    [Fact]
    public async Task Wallet_preserves_claim_when_promotion_record_is_missing()
    {
        var (service, repo, _) = CreateService();
        repo.Claims.Add(CreateClaim(10, 404));

        var voucher = Assert.Single(await service.GetMyWalletAsync(CustomerId));

        Assert.Equal(404, voucher.PromotionId);
        Assert.Equal("Blocked", voucher.Status);
        Assert.Equal("PromotionMissing", voucher.StatusReasonCode);
    }

    [Fact]
    public async Task Wallet_blocks_nonlegacy_claim_with_incomplete_snapshot()
    {
        var (service, repo, _) = CreateService();
        repo.Promotions.Add(CreatePromotion(1, whoBears: "System", endAt: DateTime.UtcNow.AddDays(5)));
        var claim = CreateClaim(10, 1);
        claim.SnapshotWhoBears = "System";
        claim.SnapshotDiscountValue = null;
        repo.Claims.Add(claim);

        var voucher = Assert.Single(await service.GetMyWalletAsync(CustomerId));

        Assert.Equal("Blocked", voucher.Status);
        Assert.Equal("SnapshotIncomplete", voucher.StatusReasonCode);
    }

    [Fact]
    public async Task Claim_populates_snapshot_fields_and_marks_it_nonlegacy()
    {
        var (service, repo, _) = CreateService();
        var promo = CreatePromotion(1, whoBears: "Shared", endAt: DateTime.UtcNow.AddDays(5));
        promo.OwnerBearsPercent = 40m;
        repo.Promotions.Add(promo);

        var response = await service.ClaimVoucherAsync(CustomerId, 1);

        var claim = Assert.Single(repo.Claims);
        Assert.False(claim.IsLegacyClaim);
        Assert.NotNull(claim.SnapshotDiscountType);
        Assert.NotNull(claim.SnapshotDiscountValue);
        Assert.NotNull(claim.SnapshotVehicleType);
        Assert.NotNull(claim.SnapshotWhoBears);
        Assert.Equal(40m, claim.SnapshotOwnerBearsPercent);
        Assert.NotNull(claim.SnapshotStartAt);
        Assert.NotNull(claim.SnapshotApprovalStatus);
        Assert.NotNull(claim.SnapshotIsActive);
        Assert.False(response.IsLegacyClaim);
    }

    [Fact]
    public async Task TryMarkUsed_is_idempotent_and_sets_booking_reference_together()
    {
        var (service, repo, _) = CreateService();
        var claim = CreateClaim(10, 1);
        repo.Claims.Add(claim);

        var first = await repo.TryMarkUsedAsync(claim.Id, CustomerId, 9001, DateTime.UtcNow);
        var second = await repo.TryMarkUsedAsync(claim.Id, CustomerId, 9002, DateTime.UtcNow);

        Assert.True(first);
        Assert.False(second);
        Assert.Equal(9001, claim.BookingId);
        Assert.NotNull(claim.UsedAt);
    }

    [Fact]
    public async Task Wallet_keeps_used_voucher_history_even_after_the_window_closed()
    {
        var (service, repo, _) = CreateService();
        repo.Promotions.Add(CreatePromotion(1, endAt: DateTime.UtcNow.AddDays(-5)));
        repo.Claims.Add(CreateClaim(10, 1, usedAt: DateTime.UtcNow.AddDays(-6)));

        var wallet = await service.GetMyWalletAsync(CustomerId);

        Assert.Single(wallet);
        Assert.NotNull(wallet[0].UsedAt);
    }

    [Fact]
    public async Task Wallet_loads_participation_counts_once_for_all_vouchers()
    {
        var (service, repo, participation) = CreateService();
        for (var id = 1; id <= 5; id++)
        {
            repo.Promotions.Add(CreatePromotion(id, whoBears: "Owner", endAt: DateTime.UtcNow.AddDays(5)));
            repo.Claims.Add(CreateClaim(100 + id, id));
            participation.Counts[id] = new PromotionParticipationCounts(2, 0, 0);
        }

        var wallet = await service.GetMyWalletAsync(CustomerId);

        Assert.Equal(5, wallet.Count);
        Assert.Equal(1, repo.BatchPromotionLoads);
        Assert.Equal(1, participation.CountCalls);
    }

    [Fact]
    public async Task Wallet_paused_campaign_is_flagged_but_still_listed()
    {
        var (service, repo, _) = CreateService();
        repo.Promotions.Add(CreatePromotion(1, isActive: false, endAt: DateTime.UtcNow.AddDays(5)));
        repo.Claims.Add(CreateClaim(10, 1));

        var wallet = await service.GetMyWalletAsync(CustomerId);

        Assert.Single(wallet);
        Assert.Equal("CampaignPaused", wallet[0].AvailabilityReasonCode);
    }

    [Fact]
    public void Booking_eligibility_rejects_voucher_for_owner_who_rejected_the_campaign()
    {
        var promo = CreatePromotion(1, whoBears: "Owner", endAt: DateTime.UtcNow.AddDays(5));
        var vehicle = new Vehicle { Id = 9, OwnerId = 77, VehicleType = "Motorbike" };

        var reason = PromotionEligibility.Check(
            promo,
            DateTime.UtcNow,
            vehicle,
            orderAmount: 500_000m,
            participationStatus: OwnerPromotionParticipationStatuses.Rejected,
            enforceParticipation: true);

        Assert.Equal("Chủ xe đã từ chối tham gia chiến dịch khuyến mãi này.", reason);
    }

    [Fact]
    public void Booking_eligibility_accepts_voucher_for_owner_who_joined_the_campaign()
    {
        var promo = CreatePromotion(1, whoBears: "Owner", endAt: DateTime.UtcNow.AddDays(5));
        var vehicle = new Vehicle { Id = 9, OwnerId = 77, VehicleType = "Motorbike" };

        var reason = PromotionEligibility.Check(
            promo,
            DateTime.UtcNow,
            vehicle,
            orderAmount: 500_000m,
            participationStatus: OwnerPromotionParticipationStatuses.Accepted,
            enforceParticipation: true);

        Assert.Null(reason);
    }

    [Fact]
    public async Task Claim_allows_upcoming_voucher_so_it_can_be_saved_now_and_used_later()
    {
        var (service, repo, _) = CreateService();
        var startAt = DateTime.UtcNow.AddDays(2);
        repo.Promotions.Add(CreatePromotion(1, whoBears: "System", startAt: startAt, endAt: DateTime.UtcNow.AddDays(10)));

        var response = await service.ClaimVoucherAsync(CustomerId, 1);

        Assert.Single(repo.Claims);
        Assert.Equal(1, response.PromotionId);
        Assert.Equal(startAt, response.StartAt);
        Assert.Null(response.UsedAt);
    }

    [Fact]
    public async Task Claim_still_rejects_expired_voucher()
    {
        var (service, repo, _) = CreateService();
        repo.Promotions.Add(CreatePromotion(1, endAt: DateTime.UtcNow.AddHours(-1)));

        await Assert.ThrowsAsync<ValidationException>(() => service.ClaimVoucherAsync(CustomerId, 1));
        Assert.Empty(repo.Claims);
    }

    [Fact]
    public async Task Hunt_exposes_start_at_for_upcoming_voucher()
    {
        var (service, repo, _) = CreateService();
        var startAt = DateTime.UtcNow.AddDays(3);
        repo.Promotions.Add(CreatePromotion(1, startAt: startAt, endAt: DateTime.UtcNow.AddDays(10)));

        var hunt = await service.GetAvailableVouchersAsync(CustomerId);

        Assert.Single(hunt);
        Assert.Equal(startAt, hunt[0].StartAt);
    }

    [Fact]
    public async Task Wallet_keeps_upcoming_voucher_and_exposes_its_start_at()
    {
        var (service, repo, _) = CreateService();
        var startAt = DateTime.UtcNow.AddDays(2);
        repo.Promotions.Add(CreatePromotion(1, whoBears: "System", startAt: startAt, endAt: DateTime.UtcNow.AddDays(10)));
        var claim = CreateClaim(10, 1);
        claim.SnapshotStartAt = startAt;
        claim.SnapshotWhoBears = "System";
        repo.Claims.Add(claim);

        var wallet = await service.GetMyWalletAsync(CustomerId);

        Assert.Single(wallet);
        Assert.Equal(startAt, wallet[0].StartAt);
        Assert.Null(wallet[0].AvailabilityReasonCode);
    }

    [Fact]
    public void Booking_eligibility_still_rejects_not_started_voucher()
    {
        var promo = CreatePromotion(1, whoBears: "System", startAt: DateTime.UtcNow.AddDays(2), endAt: DateTime.UtcNow.AddDays(10));

        var reason = PromotionEligibility.CheckBasics(promo, DateTime.UtcNow, orderAmount: 500_000m);

        Assert.Equal("Mã khuyến mãi chưa đến hạn sử dụng.", reason);
    }
}
