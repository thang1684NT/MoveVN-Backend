using MoveVN.Application.Common.Exceptions;
using MoveVN.Application.Modules.Promotions.DTOs;
using MoveVN.Application.Modules.Promotions.Interfaces;
using MoveVN.Application.Modules.Promotions.Services;
using MoveVN.Domain.Entities;

namespace MoveVN.Tests;

// Covers the promotion request validation contract:
// - code/name are required and must not be null/blank (no NRE, no DB 500).
// - validate treats a missing code as an invalid promotion, not a crash.
// - maxDiscountAmount keeps its null (no cap) vs 0 (cap at zero) meaning.
// - endAt can be omitted, set, or explicitly cleared.
public class PromotionValidationTests
{
    private sealed class FakePromotionRepository : IPromotionRepository
    {
        public Promotion? Stored;
        public Promotion? Added;
        public bool Removed;

        public Task<Promotion?> GetByIdAsync(long id, CancellationToken ct = default)
            => Task.FromResult(Stored?.Id == id ? Stored : null);

        public Task<List<Promotion>> GetByIdsAsync(IEnumerable<long> ids, CancellationToken ct = default)
            => throw new NotSupportedException();

        public Task<Promotion?> GetByCodeAsync(string code, CancellationToken ct = default)
            => Task.FromResult(Stored is not null && string.Equals(Stored.Code, code, StringComparison.OrdinalIgnoreCase) ? Stored : null);

        public Task<List<Promotion>> GetListAsync(string? keyword, bool? isActive, int page, int pageSize, CancellationToken ct = default)
            => throw new NotSupportedException();

        public Task<int> GetListCountAsync(string? keyword, bool? isActive, CancellationToken ct = default)
            => throw new NotSupportedException();

        public Task<List<Promotion>> GetActivePromotionsAsync(DateTime now, CancellationToken ct = default)
            => throw new NotSupportedException();

        public Task AddAsync(Promotion entity, CancellationToken ct = default)
        {
            Added = entity;
            return Task.CompletedTask;
        }

        public void Update(Promotion entity) => Stored = entity;

        public void Remove(Promotion entity)
        {
            Removed = true;
            if (Stored?.Id == entity.Id) Stored = null;
        }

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

        public Vehicle? Vehicle { get; set; }
        public Task<Vehicle?> GetVehicleByIdAsync(long id, CancellationToken ct = default)
            => Task.FromResult(Vehicle);

        public Task<List<Promotion>> GetPendingForOwnerAsync(long ownerId, CancellationToken ct = default)
            => throw new NotSupportedException();

        public Task<List<Promotion>> GetMyPromotionsAsync(long ownerId, CancellationToken ct = default)
            => throw new NotSupportedException();
    }

    private static (PromotionService Service, FakePromotionRepository Repo) CreateService(
        Promotion? stored = null,
        decimal serverPrice = 300_000m)
    {
        var repo = new FakePromotionRepository { Stored = stored };
        return (new PromotionService(repo, new PromotionPricingStub(serverPrice)), repo);
    }

    private static Promotion NewPromo(string code = "TEST", int usageCount = 0) => new()
    {
        Id = 1,
        Code = code,
        Name = "Test",
        DiscountType = "Fixed",
        DiscountValue = 200_000m,
        VehicleType = "All",
        WhoBears = "System",
        StartAt = DateTime.UtcNow.AddDays(-1),
        MaxUsageCount = 100,
        UsageCount = usageCount,
        IsActive = true,
        ApprovalStatus = "Approved",
        CreatedByRole = "Admin",
    };

    private static CreatePromotionRequest NewCreateRequest() => new()
    {
        Code = "TEST1",
        Name = "Test",
        DiscountType = "Fixed",
        DiscountValue = 50_000m,
        VehicleType = "All",
        WhoBears = "System",
        StartAt = DateTime.UtcNow,
        MaxUsageCount = 100,
    };

    // ---- Bug C: create with null/blank code must be a 400 validation error ----

    [Fact]
    public async Task Create_NullCode_ThrowsValidation()
    {
        var (svc, repo) = CreateService();
        var req = NewCreateRequest();
        req.Code = null!;

        var ex = await Assert.ThrowsAsync<ValidationException>(() => svc.CreateAsync(req, null, CancellationToken.None));
        Assert.Contains("Mã khuyến mãi", ex.Errors[0]);
        Assert.Null(repo.Added);
    }

    [Theory]
    [InlineData("")]
    [InlineData("   ")]
    public async Task Create_BlankCode_ThrowsValidation(string code)
    {
        var (svc, repo) = CreateService();
        var req = NewCreateRequest();
        req.Code = code;

        await Assert.ThrowsAsync<ValidationException>(() => svc.CreateAsync(req, null, CancellationToken.None));
        Assert.Null(repo.Added);
    }

    // ---- Bug D: create with null/blank name must be a 400 validation error ----

    [Fact]
    public async Task Create_NullName_ThrowsValidation()
    {
        var (svc, repo) = CreateService();
        var req = NewCreateRequest();
        req.Name = null!;

        var ex = await Assert.ThrowsAsync<ValidationException>(() => svc.CreateAsync(req, null, CancellationToken.None));
        Assert.Contains("Tên khuyến mãi", ex.Errors[0]);
        Assert.Null(repo.Added);
    }

    [Theory]
    [InlineData("")]
    [InlineData("   ")]
    public async Task Create_BlankName_ThrowsValidation(string name)
    {
        var (svc, repo) = CreateService();
        var req = NewCreateRequest();
        req.Name = name;

        await Assert.ThrowsAsync<ValidationException>(() => svc.CreateAsync(req, null, CancellationToken.None));
        Assert.Null(repo.Added);
    }

    [Fact]
    public async Task Create_Valid_PersistsNormalizedCodeAndTrimmedName()
    {
        var (svc, repo) = CreateService();
        var req = NewCreateRequest();
        req.Code = "  summer2026  ";
        req.Name = "  Summer Sale  ";

        await svc.CreateAsync(req, null, CancellationToken.None);

        Assert.NotNull(repo.Added);
        Assert.Equal("SUMMER2026", repo.Added!.Code);
        Assert.Equal("Summer Sale", repo.Added.Name);
    }

    [Fact]
    public async Task Create_DuplicateCode_ThrowsConflict()
    {
        var (svc, repo) = CreateService(NewPromo(code: "TEST1"));
        var req = NewCreateRequest();

        var ex = await Assert.ThrowsAsync<AppException>(() => svc.CreateAsync(req, null, CancellationToken.None));
        Assert.Contains("đã tồn tại", ex.Errors!.First());
        Assert.Null(repo.Added);
    }

    // ---- NOT NULL columns: explicit JSON null must not become a DB 500 ----

    [Fact]
    public async Task Create_NullDiscountType_FallsBackToDefault()
    {
        var (svc, repo) = CreateService();
        var req = NewCreateRequest();
        req.DiscountType = null!;

        await svc.CreateAsync(req, null, CancellationToken.None);

        Assert.NotNull(repo.Added);
        Assert.Equal("Fixed", repo.Added!.DiscountType);
    }

    [Fact]
    public async Task Create_NullVehicleType_FallsBackToDefault()
    {
        var (svc, repo) = CreateService();
        var req = NewCreateRequest();
        req.VehicleType = null!;

        await svc.CreateAsync(req, null, CancellationToken.None);

        Assert.NotNull(repo.Added);
        Assert.Equal("All", repo.Added!.VehicleType);
    }

    [Fact]
    public async Task Create_NullWhoBears_FallsBackToSystem()
    {
        var (svc, repo) = CreateService();
        var req = NewCreateRequest();
        req.WhoBears = null!;

        await svc.CreateAsync(req, null, CancellationToken.None);

        Assert.NotNull(repo.Added);
        Assert.Equal("System", repo.Added!.WhoBears);
        Assert.Null(repo.Added.OwnerId);
        // Admin-created platform-funded vouchers now require a second admin.
        Assert.Equal("PendingAdmin", repo.Added.ApprovalStatus);
    }

    // ---- business rules: invalid values must be rejected before persisting ----

    [Theory]
    [InlineData(0)]
    [InlineData(-1000)]
    public async Task Create_NonPositiveDiscountValue_ThrowsValidation(decimal value)
    {
        var (svc, repo) = CreateService();
        var req = NewCreateRequest();
        req.DiscountValue = value;

        await Assert.ThrowsAsync<ValidationException>(() => svc.CreateAsync(req, null, CancellationToken.None));
        Assert.Null(repo.Added);
    }

    [Fact]
    public async Task Create_PercentageAbove100_ThrowsValidation()
    {
        var (svc, repo) = CreateService();
        var req = NewCreateRequest();
        req.DiscountType = "Percentage";
        req.DiscountValue = 101;

        var ex = await Assert.ThrowsAsync<ValidationException>(() => svc.CreateAsync(req, null, CancellationToken.None));
        Assert.Contains("100%", ex.Errors[0]);
        Assert.Null(repo.Added);
    }

    [Fact]
    public async Task Create_NegativeMaxDiscountAmount_ThrowsValidation()
    {
        var (svc, repo) = CreateService();
        var req = NewCreateRequest();
        req.MaxDiscountAmount = -1;

        await Assert.ThrowsAsync<ValidationException>(() => svc.CreateAsync(req, null, CancellationToken.None));
        Assert.Null(repo.Added);
    }

    [Fact]
    public async Task Create_NegativeMinOrderAmount_ThrowsValidation()
    {
        var (svc, repo) = CreateService();
        var req = NewCreateRequest();
        req.MinOrderAmount = -1;

        await Assert.ThrowsAsync<ValidationException>(() => svc.CreateAsync(req, null, CancellationToken.None));
        Assert.Null(repo.Added);
    }

    [Fact]
    public async Task Create_ZeroMaxDiscountAmount_ThrowsValidation()
    {
        var (svc, repo) = CreateService();
        var req = NewCreateRequest();
        req.MaxDiscountAmount = 0m;

        var ex = await Assert.ThrowsAsync<ValidationException>(() => svc.CreateAsync(req, null, CancellationToken.None));
        Assert.Contains("lớn hơn 0", ex.Errors[0]);
        Assert.Null(repo.Added);
    }

    [Fact]
    public async Task Create_MaxDiscountAboveLimit_ThrowsValidation()
    {
        var (svc, repo) = CreateService();
        var req = NewCreateRequest();
        req.MaxDiscountAmount = 1_000_000_001m;

        var ex = await Assert.ThrowsAsync<ValidationException>(() => svc.CreateAsync(req, null, CancellationToken.None));
        Assert.Contains("1.000.000.000", ex.Errors[0]);
        Assert.Null(repo.Added);
    }

    [Fact]
    public async Task Create_HugeMaxDiscountAmount_ThrowsValidationInsteadOfOverflow()
    {
        var (svc, repo) = CreateService();
        var req = NewCreateRequest();
        req.MaxDiscountAmount = 5_445_454_545_454_545_545m;

        var ex = await Assert.ThrowsAsync<ValidationException>(() => svc.CreateAsync(req, null, CancellationToken.None));
        Assert.Contains("1.000.000.000", ex.Errors[0]);
        Assert.Null(repo.Added);
    }

    [Fact]
    public async Task Create_MinOrderAboveLimit_ThrowsValidation()
    {
        var (svc, repo) = CreateService();
        var req = NewCreateRequest();
        req.MinOrderAmount = 1_000_000_001m;

        var ex = await Assert.ThrowsAsync<ValidationException>(() => svc.CreateAsync(req, null, CancellationToken.None));
        Assert.Contains("1.000.000.000", ex.Errors[0]);
        Assert.Null(repo.Added);
    }

    [Fact]
    public async Task Create_FixedDiscountAboveLimit_ThrowsValidation()
    {
        var (svc, repo) = CreateService();
        var req = NewCreateRequest();
        req.DiscountValue = 1_000_000_001m;

        var ex = await Assert.ThrowsAsync<ValidationException>(() => svc.CreateAsync(req, null, CancellationToken.None));
        Assert.Contains("1.000.000.000", ex.Errors[0]);
        Assert.Null(repo.Added);
    }

    [Fact]
    public async Task Create_CodeTooLong_ThrowsValidation()
    {
        var (svc, repo) = CreateService();
        var req = NewCreateRequest();
        req.Code = new string('A', 51);

        var ex = await Assert.ThrowsAsync<ValidationException>(() => svc.CreateAsync(req, null, CancellationToken.None));
        Assert.Contains("50", ex.Errors[0]);
        Assert.Null(repo.Added);
    }

    [Fact]
    public async Task Create_NameTooLong_ThrowsValidation()
    {
        var (svc, repo) = CreateService();
        var req = NewCreateRequest();
        req.Name = new string('A', 201);

        var ex = await Assert.ThrowsAsync<ValidationException>(() => svc.CreateAsync(req, null, CancellationToken.None));
        Assert.Contains("200", ex.Errors[0]);
        Assert.Null(repo.Added);
    }

    [Fact]
    public async Task Create_DescriptionTooLong_ThrowsValidation()
    {
        var (svc, repo) = CreateService();
        var req = NewCreateRequest();
        req.Description = new string('A', 2001);

        var ex = await Assert.ThrowsAsync<ValidationException>(() => svc.CreateAsync(req, null, CancellationToken.None));
        Assert.Contains("2000", ex.Errors[0]);
        Assert.Null(repo.Added);
    }

    [Theory]
    [InlineData(0)]
    [InlineData(-5)]
    public async Task Create_NonPositiveMaxUsageCount_ThrowsValidation(int value)
    {
        var (svc, repo) = CreateService();
        var req = NewCreateRequest();
        req.MaxUsageCount = value;

        await Assert.ThrowsAsync<ValidationException>(() => svc.CreateAsync(req, null, CancellationToken.None));
        Assert.Null(repo.Added);
    }

    [Fact]
    public async Task Create_MissingStartAt_ThrowsValidation()
    {
        var (svc, repo) = CreateService();
        var req = NewCreateRequest();
        req.StartAt = default;

        await Assert.ThrowsAsync<ValidationException>(() => svc.CreateAsync(req, null, CancellationToken.None));
        Assert.Null(repo.Added);
    }

    [Fact]
    public async Task Create_EndAtBeforeStartAt_ThrowsValidation()
    {
        var (svc, repo) = CreateService();
        var req = NewCreateRequest();
        req.StartAt = DateTime.UtcNow.AddDays(2);
        req.EndAt = DateTime.UtcNow.AddDays(1);

        await Assert.ThrowsAsync<ValidationException>(() => svc.CreateAsync(req, null, CancellationToken.None));
        Assert.Null(repo.Added);
    }

    [Fact]
    public async Task Create_InvalidDiscountType_ThrowsValidation()
    {
        var (svc, repo) = CreateService();
        var req = NewCreateRequest();
        req.DiscountType = "Bogus";

        await Assert.ThrowsAsync<ValidationException>(() => svc.CreateAsync(req, null, CancellationToken.None));
        Assert.Null(repo.Added);
    }

    [Fact]
    public async Task Create_InvalidVehicleType_ThrowsValidation()
    {
        var (svc, repo) = CreateService();
        var req = NewCreateRequest();
        req.VehicleType = "Bogus";

        await Assert.ThrowsAsync<ValidationException>(() => svc.CreateAsync(req, null, CancellationToken.None));
        Assert.Null(repo.Added);
    }

    [Fact]
    public async Task Create_InvalidWhoBears_ThrowsValidation()
    {
        var (svc, repo) = CreateService();
        var req = NewCreateRequest();
        req.WhoBears = "Bogus";

        await Assert.ThrowsAsync<ValidationException>(() => svc.CreateAsync(req, null, CancellationToken.None));
        Assert.Null(repo.Added);
    }

    [Fact]
    public async Task Create_SharedWithoutOwnerPercent_ThrowsValidation()
    {
        var (svc, repo) = CreateService();
        var req = NewCreateRequest();
        req.WhoBears = "Shared";
        req.OwnerBearsPercent = null;

        await Assert.ThrowsAsync<ValidationException>(() => svc.CreateAsync(req, null, CancellationToken.None));
        Assert.Null(repo.Added);
    }

    [Fact]
    public async Task Create_SharedWithZeroOwnerPercent_ThrowsValidation()
    {
        var (svc, repo) = CreateService();
        var req = NewCreateRequest();
        req.WhoBears = "Shared";
        req.OwnerBearsPercent = 0m;

        await Assert.ThrowsAsync<ValidationException>(() => svc.CreateAsync(req, null, CancellationToken.None));
        Assert.Null(repo.Added);
    }

    [Fact]
    public async Task Create_SharedWithHundredOwnerPercent_ThrowsValidation()
    {
        var (svc, repo) = CreateService();
        var req = NewCreateRequest();
        req.WhoBears = "Shared";
        req.OwnerBearsPercent = 100m;

        await Assert.ThrowsAsync<ValidationException>(() => svc.CreateAsync(req, null, CancellationToken.None));
        Assert.Null(repo.Added);
    }

    // Issue #4 regression: a "Shared 1%" voucher effectively makes the platform
    // bear 99%, so the owner must carry a real minimum share.
    [Theory]
    [InlineData(0.01)]
    [InlineData(1)]
    [InlineData(9.99)]
    public async Task Create_SharedBelowTenPercent_ThrowsValidation(decimal ownerPercent)
    {
        var (svc, repo) = CreateService();
        var req = NewCreateRequest();
        req.WhoBears = "Shared";
        req.OwnerBearsPercent = ownerPercent;

        var ex = await Assert.ThrowsAsync<ValidationException>(() => svc.CreateAsync(req, null, CancellationToken.None));
        Assert.Contains("tối thiểu 10%", ex.Errors[0]);
        Assert.Null(repo.Added);
    }

    [Fact]
    public async Task Create_SharedAtTenPercent_IsAllowed()
    {
        var (svc, repo) = CreateService();
        var req = NewCreateRequest();
        req.WhoBears = "Shared";
        req.OwnerBearsPercent = 10m;

        await svc.CreateAsync(req, null, CancellationToken.None);

        Assert.NotNull(repo.Added);
        Assert.Equal(10m, repo.Added!.OwnerBearsPercent);
    }

    [Fact]
    public async Task Update_SharedBelowTenPercent_ThrowsValidation()
    {
        var promo = NewPromo();
        promo.WhoBears = "Shared";
        promo.OwnerBearsPercent = 50m;
        var (svc, _) = CreateService(promo);
        var req = new UpdatePromotionRequest { OwnerBearsPercent = 1m };

        var ex = await Assert.ThrowsAsync<ValidationException>(() => svc.UpdateAsync(1, req, CancellationToken.None));
        Assert.Contains("tối thiểu 10%", ex.Errors[0]);
    }

    // Issue #3 regression: admin-created platform-funded vouchers need a second,
    // different admin. The creator must not be able to approve their own money.
    [Fact]
    public async Task AdminApproval_SameAdmin_IsRejected()
    {
        var promo = NewPromo();
        promo.ApprovalStatus = "PendingAdmin";
        promo.CreatedByRole = "Admin";
        promo.CreatedByUserId = 7;
        promo.WhoBears = "System";
        var (svc, _) = CreateService(promo);

        var ex = await Assert.ThrowsAsync<ValidationException>(() =>
            svc.AdminUpdateApprovalAsync(1, "Approved", actorUserId: 7, CancellationToken.None));

        Assert.Contains("admin khác", ex.Errors[0]);
        Assert.Equal("PendingAdmin", promo.ApprovalStatus);
    }

    [Fact]
    public async Task AdminApproval_OtherAdmin_ApprovesSystemVoucher()
    {
        var promo = NewPromo();
        promo.ApprovalStatus = "PendingAdmin";
        promo.CreatedByRole = "Admin";
        promo.CreatedByUserId = 7;
        promo.WhoBears = "System";
        var (svc, _) = CreateService(promo);

        var result = await svc.AdminUpdateApprovalAsync(1, "Approved", actorUserId: 8, CancellationToken.None);

        Assert.Equal("Approved", result.ApprovalStatus);
    }

    [Fact]
    public async Task AdminApproval_SharedOwnerScoped_StillNeedsOwnerConsent()
    {
        var promo = NewPromo();
        promo.ApprovalStatus = "PendingAdmin";
        promo.CreatedByRole = "Admin";
        promo.CreatedByUserId = 7;
        promo.WhoBears = "Shared";
        promo.OwnerBearsPercent = 40m;
        promo.OwnerId = 4;
        var (svc, _) = CreateService(promo);

        var result = await svc.AdminUpdateApprovalAsync(1, "Approved", actorUserId: 8, CancellationToken.None);

        Assert.Equal("Pending", result.ApprovalStatus);
    }

    [Fact]
    public async Task Update_ChangeDiscountType_OnUnusedPromo_IsAllowed()
    {
        var (svc, _) = CreateService(NewPromo());
        var req = new UpdatePromotionRequest { DiscountType = "Percentage", DiscountValue = 10m };

        var res = await svc.UpdateAsync(1, req, CancellationToken.None);

        Assert.Equal("Percentage", res.DiscountType);
        Assert.Equal(10m, res.DiscountValue);
    }

    [Fact]
    public async Task Update_ChangeDiscountType_OnUsedPromo_IsBlocked()
    {
        var (svc, _) = CreateService(NewPromo(usageCount: 3));
        var req = new UpdatePromotionRequest { DiscountType = "Percentage" };

        await Assert.ThrowsAsync<AppException>(() => svc.UpdateAsync(1, req, CancellationToken.None));
    }

    [Fact]
    public async Task Update_InvalidDiscountType_ThrowsValidation()
    {
        var (svc, _) = CreateService(NewPromo());
        var req = new UpdatePromotionRequest { DiscountType = "Bogus" };

        await Assert.ThrowsAsync<ValidationException>(() => svc.UpdateAsync(1, req, CancellationToken.None));
    }

    [Fact]
    public async Task Update_ChangeToPercentageAbove100_ThrowsValidation()
    {
        var (svc, _) = CreateService(NewPromo());
        var req = new UpdatePromotionRequest { DiscountType = "Percentage", DiscountValue = 101m };

        await Assert.ThrowsAsync<ValidationException>(() => svc.UpdateAsync(1, req, CancellationToken.None));
    }

    [Fact]
    public async Task Update_NonPositiveDiscountValue_ThrowsValidation()
    {
        var (svc, _) = CreateService(NewPromo());
        var req = new UpdatePromotionRequest { DiscountValue = 0 };

        await Assert.ThrowsAsync<ValidationException>(() => svc.UpdateAsync(1, req, CancellationToken.None));
    }

    [Fact]
    public async Task Update_NonPositiveMaxUsageCount_ThrowsValidation()
    {
        var (svc, _) = CreateService(NewPromo());
        var req = new UpdatePromotionRequest { MaxUsageCount = 0 };

        await Assert.ThrowsAsync<ValidationException>(() => svc.UpdateAsync(1, req, CancellationToken.None));
    }

    [Fact]
    public async Task Update_EndAtBeforeStartAt_ThrowsValidation()
    {
        var (svc, _) = CreateService(NewPromo());
        var req = new UpdatePromotionRequest { EndAt = DateTime.UtcNow.AddDays(-2) };

        await Assert.ThrowsAsync<ValidationException>(() => svc.UpdateAsync(1, req, CancellationToken.None));
    }

    [Fact]
    public async Task Update_SharedWithoutValidOwnerPercent_ThrowsValidation()
    {
        var (svc, _) = CreateService(NewPromo());
        var req = new UpdatePromotionRequest { WhoBears = "Shared", OwnerBearsPercent = null };

        await Assert.ThrowsAsync<ValidationException>(() => svc.UpdateAsync(1, req, CancellationToken.None));
    }

    // ---- Bug E: validate with null/blank code must not throw ----

    [Fact]
    public async Task Validate_NullCode_ReturnsInvalid()
    {
        var (svc, _) = CreateService(NewPromo());
        var req = new ApplyPromotionRequest { Code = null!, VehicleId = 10, TotalAmount = 300_000m };

        var res = await svc.ValidateAndCalculateAsync(req, customerId: 3, CancellationToken.None);

        Assert.False(res.Success);
        Assert.Contains("bắt buộc", res.Message);
    }

    [Theory]
    [InlineData("")]
    [InlineData("   ")]
    public async Task Validate_BlankCode_ReturnsInvalid(string code)
    {
        var (svc, _) = CreateService(NewPromo());
        var req = new ApplyPromotionRequest { Code = code, VehicleId = 10, TotalAmount = 300_000m };

        var res = await svc.ValidateAndCalculateAsync(req, customerId: 3, CancellationToken.None);

        Assert.False(res.Success);
    }

    // ---- Valid create + validate still work ----

    [Fact]
    public async Task Validate_ValidFixedVoucher_Succeeds()
    {
        var (svc, _) = CreateService(NewPromo());
        var req = new ApplyPromotionRequest
        {
            Code = "TEST",
            VehicleId = 10,
            TotalAmount = 300_000m, // deliberately ignored: server prices the order
            StartDate = new DateTime(2026, 11, 1, 8, 0, 0, DateTimeKind.Utc),
            EndDate = new DateTime(2026, 11, 2, 8, 0, 0, DateTimeKind.Utc),
        };

        var res = await svc.ValidateAndCalculateAsync(req, customerId: 3, CancellationToken.None);

        Assert.True(res.Success);
        Assert.Equal(200_000m, res.DiscountAmount);
        Assert.Equal(100_000m, res.FinalAmount);
    }

    // ---- maxDiscountAmount semantics: null = no cap, 0 = cap at zero, >0 = cap ----

    [Fact]
    public async Task Validate_NullMaxDiscountAmount_KeepsFullDiscount()
    {
        var promo = NewPromo();
        promo.MaxDiscountAmount = null;
        var (svc, _) = CreateService(promo);
        var req = new ApplyPromotionRequest
        {
            Code = "TEST",
            VehicleId = 10,
            TotalAmount = 300_000m, // deliberately ignored: server prices the order
            StartDate = new DateTime(2026, 11, 1, 8, 0, 0, DateTimeKind.Utc),
            EndDate = new DateTime(2026, 11, 2, 8, 0, 0, DateTimeKind.Utc),
        };

        var res = await svc.ValidateAndCalculateAsync(req, customerId: 3, CancellationToken.None);

        Assert.True(res.Success);
        Assert.Equal(200_000m, res.DiscountAmount);
    }

    [Fact]
    public async Task Validate_ZeroMaxDiscountAmount_CapsDiscountAtZero()
    {
        var promo = NewPromo();
        promo.MaxDiscountAmount = 0m;
        var (svc, _) = CreateService(promo);
        var req = new ApplyPromotionRequest
        {
            Code = "TEST",
            VehicleId = 10,
            TotalAmount = 300_000m, // deliberately ignored: server prices the order
            StartDate = new DateTime(2026, 11, 1, 8, 0, 0, DateTimeKind.Utc),
            EndDate = new DateTime(2026, 11, 2, 8, 0, 0, DateTimeKind.Utc),
        };

        var res = await svc.ValidateAndCalculateAsync(req, customerId: 3, CancellationToken.None);

        Assert.True(res.Success);
        Assert.Equal(0m, res.DiscountAmount);
        Assert.Equal(300_000m, res.FinalAmount);
    }

    [Fact]
    public async Task Validate_PositiveMaxDiscountAmount_CapsDiscount()
    {
        var promo = NewPromo();
        promo.MaxDiscountAmount = 50_000m;
        var (svc, _) = CreateService(promo);
        var req = new ApplyPromotionRequest
        {
            Code = "TEST",
            VehicleId = 10,
            TotalAmount = 300_000m, // deliberately ignored: server prices the order
            StartDate = new DateTime(2026, 11, 1, 8, 0, 0, DateTimeKind.Utc),
            EndDate = new DateTime(2026, 11, 2, 8, 0, 0, DateTimeKind.Utc),
        };

        var res = await svc.ValidateAndCalculateAsync(req, customerId: 3, CancellationToken.None);

        Assert.True(res.Success);
        Assert.Equal(50_000m, res.DiscountAmount);
    }

    // ---- endAt semantics: omitted keeps value, value sets it, clear nulls it ----

    [Fact]
    public async Task Update_ValidEndAt_SetsValue()
    {
        var end = DateTime.UtcNow.AddDays(7);
        var (svc, _) = CreateService(NewPromo());
        var req = new UpdatePromotionRequest { EndAt = end };

        var res = await svc.UpdateAsync(1, req, CancellationToken.None);

        Assert.Equal(end, res.EndAt);
    }

    [Fact]
    public async Task Update_OmittedEndAt_KeepsExistingValue()
    {
        var end = DateTime.UtcNow.AddDays(7);
        var promo = NewPromo();
        promo.EndAt = end;
        var (svc, _) = CreateService(promo);
        var req = new UpdatePromotionRequest { Name = "New name" };

        var res = await svc.UpdateAsync(1, req, CancellationToken.None);

        Assert.Equal(end, res.EndAt);
    }

    [Fact]
    public async Task Update_ClearEndAt_SetsNull()
    {
        var promo = NewPromo();
        promo.EndAt = DateTime.UtcNow.AddDays(7);
        var (svc, _) = CreateService(promo);
        var req = new UpdatePromotionRequest { EndAt = null, ClearEndAt = true };

        var res = await svc.UpdateAsync(1, req, CancellationToken.None);

        Assert.Null(res.EndAt);
    }

    [Fact]
    public async Task Update_NullEndAtWithoutClear_KeepsExistingValue()
    {
        var end = DateTime.UtcNow.AddDays(7);
        var promo = NewPromo();
        promo.EndAt = end;
        var (svc, _) = CreateService(promo);
        var req = new UpdatePromotionRequest { EndAt = null, ClearEndAt = null };

        var res = await svc.UpdateAsync(1, req, CancellationToken.None);

        Assert.Equal(end, res.EndAt);
    }

    // ---- maxDiscountAmount update semantics ----

    [Fact]
    public async Task Update_ClearMaxDiscountAmount_SetsNull()
    {
        var promo = NewPromo();
        promo.MaxDiscountAmount = 50_000m;
        var (svc, _) = CreateService(promo);
        var req = new UpdatePromotionRequest { MaxDiscountAmount = null, ClearMaxDiscountAmount = true };

        var res = await svc.UpdateAsync(1, req, CancellationToken.None);

        Assert.Null(res.MaxDiscountAmount);
    }

    [Fact]
    public async Task Update_ChangedMaxDiscountAmountToZero_ThrowsValidation()
    {
        var promo = NewPromo();
        promo.MaxDiscountAmount = 50_000m;
        var (svc, _) = CreateService(promo);
        var req = new UpdatePromotionRequest { MaxDiscountAmount = 0m };

        var ex = await Assert.ThrowsAsync<ValidationException>(() => svc.UpdateAsync(1, req, CancellationToken.None));
        Assert.Contains("lớn hơn 0", ex.Errors[0]);
    }

    [Fact]
    public async Task Update_HugeMaxDiscountAmount_ThrowsValidationInsteadOfOverflow()
    {
        var promo = NewPromo();
        promo.MaxDiscountAmount = 50_000m;
        var (svc, _) = CreateService(promo);
        var req = new UpdatePromotionRequest { MaxDiscountAmount = 5_445_454_545_454_545_545m };

        var ex = await Assert.ThrowsAsync<ValidationException>(() => svc.UpdateAsync(1, req, CancellationToken.None));
        Assert.Contains("1.000.000.000", ex.Errors[0]);
    }

    [Fact]
    public async Task Update_UnchangedZeroMaxDiscountAmount_IsAllowed()
    {
        var promo = NewPromo();
        promo.MaxDiscountAmount = 0m;
        var (svc, _) = CreateService(promo);
        var req = new UpdatePromotionRequest { Name = "Renamed", MaxDiscountAmount = 0m };

        var res = await svc.UpdateAsync(1, req, CancellationToken.None);

        Assert.Equal("Renamed", res.Name);
        Assert.Equal(0m, res.MaxDiscountAmount);
    }

    [Fact]
    public async Task Update_NameTooLong_ThrowsValidation()
    {
        var (svc, _) = CreateService(NewPromo());
        var req = new UpdatePromotionRequest { Name = new string('A', 201) };

        var ex = await Assert.ThrowsAsync<ValidationException>(() => svc.UpdateAsync(1, req, CancellationToken.None));
        Assert.Contains("200", ex.Errors[0]);
    }

    [Fact]
    public async Task Update_NullMaxDiscountAmountWithoutClear_KeepsExistingValue()
    {
        var promo = NewPromo();
        promo.MaxDiscountAmount = 50_000m;
        var (svc, _) = CreateService(promo);
        var req = new UpdatePromotionRequest { MaxDiscountAmount = null, ClearMaxDiscountAmount = null };

        var res = await svc.UpdateAsync(1, req, CancellationToken.None);

        Assert.Equal(50_000m, res.MaxDiscountAmount);
    }

    // ---- D9: a no-op save on a used promo must not be blocked ----

    [Fact]
    public async Task Update_NoOpFinancialFields_OnUsedPromo_IsAllowed()
    {
        var promo = NewPromo(usageCount: 3);
        promo.MaxDiscountAmount = null;
        promo.MinOrderAmount = null;
        promo.EndAt = null;
        var (svc, _) = CreateService(promo);
        var req = new UpdatePromotionRequest
        {
            Name = "New name",
            DiscountValue = promo.DiscountValue,
            MaxDiscountAmount = null,
            MinOrderAmount = null,
            VehicleType = promo.VehicleType,
            WhoBears = promo.WhoBears,
            OwnerBearsPercent = null,
            StartAt = promo.StartAt,
            EndAt = null,
            MaxUsageCount = promo.MaxUsageCount,
            ClearEndAt = true,
            ClearMaxDiscountAmount = true,
            ClearMinOrderAmount = true,
        };

        var res = await svc.UpdateAsync(1, req, CancellationToken.None);

        Assert.Equal("New name", res.Name);
    }

    [Fact]
    public async Task Update_ClearEndAt_OnUsedPromo_IsBlocked()
    {
        var promo = NewPromo(usageCount: 3);
        promo.EndAt = DateTime.UtcNow.AddDays(7);
        var (svc, _) = CreateService(promo);
        var req = new UpdatePromotionRequest { EndAt = null, ClearEndAt = true };

        await Assert.ThrowsAsync<AppException>(() => svc.UpdateAsync(1, req, CancellationToken.None));
    }

    // ---- Bug #11b: voucher gắn chủ xe (Owner/Shared + OwnerId) chỉ dùng được cho xe của chính chủ đó ----

    [Fact]
    public async Task Validate_OwnerBoundPromo_OnOtherOwnersVehicle_Fails()
    {
        var promo = NewPromo();
        promo.OwnerId = 101;
        promo.WhoBears = "Shared";
        var (svc, repo) = CreateService(promo);
        repo.Vehicle = new Vehicle { Id = 10, OwnerId = 202, VehicleType = "Motorbike" };
        var req = new ApplyPromotionRequest
        {
            Code = "TEST",
            VehicleId = 10,
            TotalAmount = 300_000m,
            StartDate = DateTime.UtcNow.AddDays(1),
            EndDate = DateTime.UtcNow.AddDays(2),
        };

        var res = await svc.ValidateAndCalculateAsync(req, customerId: 3, CancellationToken.None);

        Assert.False(res.Success);
        Assert.Contains("chỉ áp dụng cho xe", res.Message);
    }

    [Fact]
    public async Task Validate_OwnerBoundPromo_OnOwnersVehicle_Succeeds()
    {
        var promo = NewPromo();
        promo.OwnerId = 101;
        promo.WhoBears = "Owner";
        var (svc, repo) = CreateService(promo);
        repo.Vehicle = new Vehicle { Id = 10, OwnerId = 101, VehicleType = "Motorbike" };
        var req = new ApplyPromotionRequest
        {
            Code = "TEST",
            VehicleId = 10,
            TotalAmount = 300_000m,
            StartDate = DateTime.UtcNow.AddDays(1),
            EndDate = DateTime.UtcNow.AddDays(2),
        };

        var res = await svc.ValidateAndCalculateAsync(req, customerId: 3, CancellationToken.None);

        Assert.True(res.Success);
        Assert.Equal(200_000m, res.DiscountAmount);
    }
}
