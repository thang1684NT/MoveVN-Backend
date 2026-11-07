using MoveVN.Application.Common.Exceptions;
using MoveVN.Application.Modules.Promotions.DTOs;
using MoveVN.Application.Modules.Promotions.Interfaces;
using MoveVN.Application.Modules.Promotions.Services;
using MoveVN.Domain.Entities;

namespace MoveVN.Tests;

// Opting in to an ended/paused global campaign must fail closed: the owner UI
// used to toast "Xe của bạn đã có thể sử dụng mã này" while checkout rejected
// the same code on every booking.
public class PromotionParticipationTests
{
    private sealed class FakePromotionRepository : IPromotionRepository
    {
        public Promotion? Stored;

        public Task<Promotion?> GetByIdAsync(long id, CancellationToken ct = default)
            => Task.FromResult(Stored?.Id == id ? Stored : null);
        public Task<List<Promotion>> GetByIdsAsync(IEnumerable<long> ids, CancellationToken ct = default)
            => throw new NotSupportedException();
        public Task<Promotion?> GetByCodeAsync(string code, CancellationToken ct = default)
            => throw new NotSupportedException();
        public Task<int> CountLrtnForCustomerSinceAsync(long customerId, DateTime since, CancellationToken ct = default)
            => Task.FromResult(0);
        public Task<List<Promotion>> GetListAsync(string? keyword, bool? isActive, int page, int pageSize, CancellationToken ct = default)
            => Task.FromResult(Stored is null ? [] : new List<Promotion> { Stored });
        public Task<int> GetListCountAsync(string? keyword, bool? isActive, CancellationToken ct = default)
            => throw new NotSupportedException();
        public Task<List<Promotion>> GetActivePromotionsAsync(DateTime now, CancellationToken ct = default)
            => throw new NotSupportedException();
        public Task AddAsync(Promotion entity, CancellationToken ct = default)
            => throw new NotSupportedException();
        public void Update(Promotion entity) => Stored = entity;
        public void Remove(Promotion entity) => Stored = null;
        public Task<int> SaveChangesAsync(CancellationToken ct = default) => Task.FromResult(1);
        public Task<List<PromotionUsage>> GetUsagesAsync(long promotionId, CancellationToken ct = default)
            => throw new NotSupportedException();
        public Task<List<PromotionUsage>> GetUsagesByBookingAsync(long bookingId, CancellationToken ct = default)
            => throw new NotSupportedException();
        public Task AddUsageAsync(PromotionUsage usage, CancellationToken ct = default)
            => throw new NotSupportedException();
        public Task<bool> TryConsumeUsageAsync(long promotionId, CancellationToken ct = default)
            => throw new NotSupportedException();
        public Task<int> CountActiveUsagesByUserAsync(long promotionId, long userId, CancellationToken ct = default)
            => throw new NotSupportedException();
        public Task<Vehicle?> GetVehicleByIdAsync(long id, CancellationToken ct = default)
            => throw new NotSupportedException();
        public Task<List<Promotion>> GetPendingForOwnerAsync(long ownerId, CancellationToken ct = default)
            => throw new NotSupportedException();
        public Task<List<Promotion>> GetMyPromotionsAsync(long ownerId, CancellationToken ct = default)
            => throw new NotSupportedException();
    }

    private sealed class FakeParticipationRepository : IOwnerPromotionParticipationRepository
    {
        public readonly Dictionary<(long PromotionId, long OwnerId), OwnerPromotionParticipation> Rows = [];
        public int UpsertCalls;

        public Task<OwnerPromotionParticipation?> GetAsync(long promotionId, long ownerId, CancellationToken ct = default)
            => Task.FromResult(Rows.TryGetValue((promotionId, ownerId), out var row) ? row : null);

        public Task<List<OwnerPromotionParticipation>> GetByPromotionsAsync(
            IEnumerable<long> promotionIds, long ownerId, CancellationToken ct = default)
            => Task.FromResult(Rows.Values
                .Where(r => r.OwnerId == ownerId && promotionIds.Contains(r.PromotionId))
                .ToList());

        public Task<Dictionary<long, PromotionParticipationCounts>> GetCountsAsync(
            IEnumerable<long> promotionIds, CancellationToken ct = default)
            => Task.FromResult(new Dictionary<long, PromotionParticipationCounts>());

        public Task<int> CountLiveUsagesForOwnerAsync(long promotionId, long ownerId, CancellationToken ct = default)
            => Task.FromResult(0);

        public Task<OwnerPromotionParticipation> UpsertAsync(
            long promotionId, long ownerId, string status, DateTime now, CancellationToken ct = default)
        {
            UpsertCalls++;
            var row = new OwnerPromotionParticipation
            {
                Id = 1,
                PromotionId = promotionId,
                OwnerId = ownerId,
                Status = status,
                UpdatedAt = now,
            };
            Rows[(promotionId, ownerId)] = row;
            return Task.FromResult(row);
        }
    }

    private const long OwnerId = 22;

    private static Promotion NewGlobalCampaign(bool isActive = true, DateTime? endAt = null) => new()
    {
        Id = 7,
        Code = "GLOBAL",
        Name = "Global campaign",
        DiscountType = "Fixed",
        DiscountValue = 50_000m,
        VehicleType = "All",
        WhoBears = "Owner",
        OwnerId = null,
        StartAt = DateTime.UtcNow.AddDays(-1),
        EndAt = endAt,
        MaxUsageCount = 100,
        IsActive = isActive,
        ApprovalStatus = "Approved",
        CreatedByRole = "Admin",
    };

    private static (PromotionService Service, FakePromotionRepository Promos, FakeParticipationRepository Participations)
        CreateService(Promotion promo, OwnerPromotionParticipation? existing = null)
    {
        var promos = new FakePromotionRepository { Stored = promo };
        var participations = new FakeParticipationRepository();
        if (existing is not null)
            participations.Rows[(existing.PromotionId, existing.OwnerId)] = existing;
        return (new PromotionService(promos, participationRepo: participations), promos, participations);
    }

    [Fact]
    public async Task Accept_EndedCampaign_IsRejected()
    {
        var promo = NewGlobalCampaign(endAt: DateTime.UtcNow.AddMinutes(-1));
        var (svc, _, participations) = CreateService(promo);

        var ex = await Assert.ThrowsAsync<ValidationException>(() =>
            svc.SetParticipationAsync(promo.Id, OwnerId, accept: true, CancellationToken.None));

        Assert.Contains(ex.Errors, e => e.Contains("hết hạn"));
        Assert.Equal(0, participations.UpsertCalls);
    }

    [Fact]
    public async Task Accept_PausedCampaign_IsRejected()
    {
        var promo = NewGlobalCampaign(isActive: false, endAt: DateTime.UtcNow.AddDays(7));
        var (svc, _, participations) = CreateService(promo);

        var ex = await Assert.ThrowsAsync<ValidationException>(() =>
            svc.SetParticipationAsync(promo.Id, OwnerId, accept: true, CancellationToken.None));

        Assert.Contains(ex.Errors, e => e.Contains("tạm dừng"));
        Assert.Equal(0, participations.UpsertCalls);
    }

    [Fact]
    public async Task Accept_LiveCampaign_Succeeds()
    {
        var promo = NewGlobalCampaign(endAt: DateTime.UtcNow.AddDays(7));
        var (svc, _, participations) = CreateService(promo);

        var result = await svc.SetParticipationAsync(promo.Id, OwnerId, accept: true, CancellationToken.None);

        Assert.Equal(OwnerPromotionParticipationStatuses.Accepted, result.ParticipationStatus);
        Assert.Equal(1, participations.UpsertCalls);
    }

    [Fact]
    public async Task Withdraw_EndedCampaign_StillAllowed()
    {
        // Withdrawal never invalidates historical bookings, so owners may leave a
        // campaign that has already ended; only new opt-ins are blocked.
        var promo = NewGlobalCampaign(endAt: DateTime.UtcNow.AddMinutes(-1));
        var existing = new OwnerPromotionParticipation
        {
            Id = 3,
            PromotionId = promo.Id,
            OwnerId = OwnerId,
            Status = OwnerPromotionParticipationStatuses.Accepted,
        };
        var (svc, _, participations) = CreateService(promo, existing);

        var result = await svc.SetParticipationAsync(promo.Id, OwnerId, accept: false, CancellationToken.None);

        Assert.Equal(OwnerPromotionParticipationStatuses.Withdrawn, result.ParticipationStatus);
        Assert.Equal(1, participations.UpsertCalls);
    }
}
