using MoveVN.Application.Modules.Promotions.DTOs;
using MoveVN.Application.Modules.Promotions.Interfaces;
using MoveVN.Application.Modules.Promotions.Services;
using MoveVN.Domain.Entities;

namespace MoveVN.Tests;

// Guard: a voucher may never consume the whole order. The validate API must
// reject discounts that would leave a 0đ (or negative) rental, so the UI never
// shows an "applied" discount only to fail later at booking creation.
public class PromotionValidateGuardTests
{
    private sealed class FakePromotionRepository : IPromotionRepository
    {
        public Promotion? Stored;

        public Task<Promotion?> GetByCodeAsync(string code, CancellationToken ct = default)
            => Task.FromResult(Stored is not null && string.Equals(Stored.Code, code, StringComparison.OrdinalIgnoreCase) ? Stored : null);
        public Task<Promotion?> GetByIdAsync(long id, CancellationToken ct = default)
            => Task.FromResult(Stored?.Id == id ? Stored : null);
        public Task<List<Promotion>> GetByIdsAsync(IEnumerable<long> ids, CancellationToken ct = default)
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
        public void Remove(Promotion entity) => throw new NotSupportedException();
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

    private static (PromotionService Service, FakePromotionRepository Repo) CreateService(
        Promotion promo,
        decimal serverPrice = 500_000m)
    {
        var repo = new FakePromotionRepository { Stored = promo };
        return (new PromotionService(repo, new PromotionPricingStub(serverPrice)), repo);
    }

    private static Promotion NewPromo(string code = "TEST") => new()
    {
        Id = 1,
        Code = code,
        Name = "Test",
        DiscountType = "Fixed",
        DiscountValue = 200_000m,
        VehicleType = "All",
        WhoBears = "Owner",
        StartAt = DateTime.UtcNow.AddDays(-1),
        MaxUsageCount = 100,
        UsageCount = 0,
        IsActive = true,
        ApprovalStatus = "Approved",
        CreatedByRole = "Admin",
    };

    private static ApplyPromotionRequest Req(string code, decimal serverPrice) => new()
    {
        Code = code,
        VehicleId = 10,
        // Kept to prove it is ignored; the service prices from vehicle + window.
        TotalAmount = serverPrice,
        StartDate = new DateTime(2026, 11, 1, 8, 0, 0, DateTimeKind.Utc),
        EndDate = new DateTime(2026, 11, 2, 8, 0, 0, DateTimeKind.Utc),
    };

    [Fact]
    public async Task Validate_OrderBelowFixedVoucher_Fails()
    {
        var (svc, _) = CreateService(NewPromo(), serverPrice: 108_570m);

        var res = await svc.ValidateAndCalculateAsync(Req("TEST", 108_570m), customerId: 3, CancellationToken.None);

        Assert.False(res.Success);
        Assert.Equal(0m, res.DiscountAmount);
    }

    [Fact]
    public async Task Validate_OrderEqualsFixedVoucher_Fails()
    {
        var (svc, _) = CreateService(NewPromo(), serverPrice: 200_000m);

        var res = await svc.ValidateAndCalculateAsync(Req("TEST", 200_000m), customerId: 3, CancellationToken.None);

        Assert.False(res.Success);
    }

    [Fact]
    public async Task Validate_OrderAboveFixedVoucher_Succeeds()
    {
        var (svc, _) = CreateService(NewPromo());

        var res = await svc.ValidateAndCalculateAsync(Req("TEST", 500_000m), customerId: 3, CancellationToken.None);

        Assert.True(res.Success);
        Assert.Equal(200_000m, res.DiscountAmount);
        Assert.Equal(300_000m, res.FinalAmount);
    }

    [Fact]
    public async Task Validate_FullPercentVoucher_Fails()
    {
        var promo = NewPromo();
        promo.DiscountType = "Percent";
        promo.DiscountValue = 100m;
        var (svc, _) = CreateService(promo);

        var res = await svc.ValidateAndCalculateAsync(Req("TEST", 500_000m), customerId: 3, CancellationToken.None);

        Assert.False(res.Success);
    }

    [Fact]
    public async Task Validate_HalfPercentVoucher_Succeeds()
    {
        var promo = NewPromo();
        promo.DiscountType = "Percent";
        promo.DiscountValue = 50m;
        var (svc, _) = CreateService(promo);

        var res = await svc.ValidateAndCalculateAsync(Req("TEST", 500_000m), customerId: 3, CancellationToken.None);

        Assert.True(res.Success);
        Assert.Equal(250_000m, res.DiscountAmount);
        Assert.Equal(250_000m, res.FinalAmount);
    }

    [Fact]
    public async Task Validate_BelowMinOrderAmount_Fails()
    {
        var promo = NewPromo();
        promo.MinOrderAmount = 300_000m;
        var (svc, _) = CreateService(promo, serverPrice: 250_000m);

        var res = await svc.ValidateAndCalculateAsync(Req("TEST", 250_000m), customerId: 3, CancellationToken.None);

        Assert.False(res.Success);
        Assert.Contains("tối thiểu", res.Message);
    }

    [Fact]
    public async Task Validate_MinOrderAmountMet_AndVoucherBelowOrder_Succeeds()
    {
        var promo = NewPromo();
        promo.MinOrderAmount = 300_000m;
        var (svc, _) = CreateService(promo, serverPrice: 350_000m);

        var res = await svc.ValidateAndCalculateAsync(Req("TEST", 350_000m), customerId: 3, CancellationToken.None);

        Assert.True(res.Success);
        Assert.Equal(200_000m, res.DiscountAmount);
        Assert.Equal(150_000m, res.FinalAmount);
    }

    // ---- shared eligibility rule (PromotionEligibility) ----
    // OWNER/SHARED vouchers are created as "Pending" and stay unapproved until the
    // owner acts. The preview must reject them, and creation now uses the same
    // rule, so a code shown as usable here is also accepted at checkout.

    [Theory]
    [InlineData("Pending", "chờ chủ xe duyệt")]
    [InlineData("Rejected", "từ chối")]
    public async Task Validate_UnapprovedVoucher_IsRejected(string approvalStatus, string expectedMessage)
    {
        var promo = NewPromo();
        promo.ApprovalStatus = approvalStatus;
        var (svc, _) = CreateService(promo);

        var res = await svc.ValidateAndCalculateAsync(Req("TEST", 500_000m), customerId: 3, CancellationToken.None);

        Assert.False(res.Success);
        Assert.Contains(expectedMessage, res.Message);
        Assert.Equal(0m, res.DiscountAmount);
    }

    [Fact]
    public async Task Validate_ExhaustedQuota_IsRejected()
    {
        var promo = NewPromo();
        promo.MaxUsageCount = 5;
        promo.UsageCount = 5;
        var (svc, _) = CreateService(promo);

        var res = await svc.ValidateAndCalculateAsync(Req("TEST", 500_000m), customerId: 3, CancellationToken.None);

        Assert.False(res.Success);
        Assert.Contains("hết lượt", res.Message);
    }

    [Fact]
    public async Task Validate_StartAtInFuture_IsRejected()
    {
        var promo = NewPromo();
        promo.StartAt = DateTime.UtcNow.AddHours(1);
        var (svc, _) = CreateService(promo);

        var res = await svc.ValidateAndCalculateAsync(Req("TEST", 500_000m), customerId: 3, CancellationToken.None);

        Assert.False(res.Success);
        Assert.Contains("chưa đến hạn", res.Message);
    }

    [Fact]
    public async Task Validate_EndAtInPast_IsRejected()
    {
        var promo = NewPromo();
        promo.EndAt = DateTime.UtcNow.AddMinutes(-1);
        var (svc, _) = CreateService(promo);

        var res = await svc.ValidateAndCalculateAsync(Req("TEST", 500_000m), customerId: 3, CancellationToken.None);

        Assert.False(res.Success);
        Assert.Contains("hết hạn", res.Message);
    }

    [Fact]
    public async Task Validate_InactiveVoucher_IsRejected()
    {
        var promo = NewPromo();
        promo.IsActive = false;
        var (svc, _) = CreateService(promo);

        var res = await svc.ValidateAndCalculateAsync(Req("TEST", 500_000m), customerId: 3, CancellationToken.None);

        Assert.False(res.Success);
        Assert.Contains("vô hiệu hóa", res.Message);
    }
}
