using Microsoft.EntityFrameworkCore;
using MoveVN.Application.Common.Exceptions;
using MoveVN.Application.Modules.Promotions.DTOs;
using MoveVN.Application.Modules.Promotions.Interfaces;
using MoveVN.Application.Modules.Promotions.Services;
using MoveVN.Domain.Entities;
using MoveVN.Infrastructure.Persistence;
using MoveVN.Infrastructure.Persistence.Repositories;

namespace MoveVN.Tests;

// Admin-created promotions must keep the selected owner even when the platform
// (System) funds the discount, and must reject ids that are not active owners.
public class PromotionOwnerScopeTests
{
    private const long OwnerId = 22;

    private sealed class FakePromotionRepository : IPromotionRepository
    {
        public Promotion? Added;

        public Task<Promotion?> GetByIdAsync(long id, CancellationToken ct = default)
            => Task.FromResult(Added?.Id == id ? Added : null);
        public Task<List<Promotion>> GetByIdsAsync(IEnumerable<long> ids, CancellationToken ct = default)
            => throw new NotSupportedException();
        public Task<int> CountLrtnForCustomerSinceAsync(long customerId, DateTime since, CancellationToken ct = default)
            => Task.FromResult(0);
        public Task<Promotion?> GetByCodeAsync(string code, CancellationToken ct = default)
            => Task.FromResult<Promotion?>(null);
        public Task<List<Promotion>> GetListAsync(string? keyword, bool? isActive, int page, int pageSize, CancellationToken ct = default)
            => throw new NotSupportedException();
        public Task<int> GetListCountAsync(string? keyword, bool? isActive, CancellationToken ct = default)
            => throw new NotSupportedException();
        public Task<List<Promotion>> GetActivePromotionsAsync(DateTime now, CancellationToken ct = default)
            => throw new NotSupportedException();
        public Task AddAsync(Promotion entity, CancellationToken ct = default)
        {
            entity.Id = 100;
            Added = entity;
            return Task.CompletedTask;
        }
        public void Update(Promotion entity) => Added = entity;
        public void Remove(Promotion entity) => Added = null;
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

    private static AppDbContext NewDb() =>
        new(new DbContextOptionsBuilder<AppDbContext>()
            .UseInMemoryDatabase(Guid.NewGuid().ToString())
            .Options);

    private static async Task<AppDbContext> DbWithUserRolesAsync(long userId, string role, string status)
    {
        var db = NewDb();
        db.Users.Add(new User
        {
            Id = userId,
            FullName = role == "Owner" ? "Owner test" : "Customer test",
            Email = $"user{userId}@test.local",
            Status = status,
        });
        db.Roles.Add(new Role { Id = role == "Owner" ? 2 : 1, Name = role });
        db.UserRoles.Add(new UserRole { Id = userId, UserId = userId, RoleId = role == "Owner" ? 2 : 1 });
        await db.SaveChangesAsync();
        return db;
    }

    private static CreatePromotionRequest NewRequest(string whoBears = "System") => new()
    {
        Code = "OWNERSCOPE1",
        Name = "Owner scoped",
        DiscountType = "Fixed",
        DiscountValue = 50_000m,
        VehicleType = "All",
        WhoBears = whoBears,
        OwnerId = OwnerId,
        StartAt = DateTime.UtcNow.AddDays(1),
        EndAt = DateTime.UtcNow.AddDays(30),
        MaxUsageCount = 10,
    };

    [Fact]
    public async Task AdminCreate_OwnerScopedSystem_KeepsOwnerIdAndWaitsForSecondAdmin()
    {
        using var db = await DbWithUserRolesAsync(OwnerId, "Owner", "Active");
        var promos = new FakePromotionRepository();
        var svc = new PromotionService(promos, userRepo: new UserRepository(db, null!));

        var result = await svc.CreateAsync(
            NewRequest(), PromotionActor.Admin(1), CancellationToken.None);

        Assert.Equal(OwnerId, result.OwnerId);
        Assert.Equal("System", result.WhoBears);
        // Platform-funded: a different admin must approve before it is usable.
        Assert.Equal("PendingAdmin", result.ApprovalStatus);
        Assert.Equal(1, result.CreatedByUserId);
        Assert.Equal("OwnerSpecific", result.Scope);
        Assert.Equal(OwnerId, promos.Added!.OwnerId);
    }

    [Fact]
    public async Task AdminCreate_OwnerIdThatIsNotAnOwner_IsRejected()
    {
        using var db = await DbWithUserRolesAsync(7, "Customer", "Active");
        var promos = new FakePromotionRepository();
        var svc = new PromotionService(promos, userRepo: new UserRepository(db, null!));
        var request = NewRequest();
        request.OwnerId = 7;

        var ex = await Assert.ThrowsAsync<ValidationException>(() =>
            svc.CreateAsync(request, PromotionActor.Admin(1), CancellationToken.None));

        Assert.Contains(ex.Errors, e => e.Contains("Không tìm thấy chủ xe"));
        Assert.Null(promos.Added);
    }

    [Fact]
    public async Task OwnerCreate_SpoofedOwnerId_IsForcedToTokenOwner()
    {
        // No user repository: owner identity must not depend on the body at all.
        var promos = new FakePromotionRepository();
        var svc = new PromotionService(promos);
        var request = NewRequest(whoBears: "Owner");
        request.OwnerId = 999;

        var result = await svc.CreateAsync(
            request, PromotionActor.Owner(OwnerId), CancellationToken.None);

        Assert.Equal(OwnerId, result.OwnerId);
        Assert.Equal("Pending", result.ApprovalStatus);
        Assert.Equal("Owner", result.CreatedByRole);
    }
}
