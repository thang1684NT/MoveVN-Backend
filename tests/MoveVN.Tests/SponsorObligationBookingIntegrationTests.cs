using Microsoft.Data.Sqlite;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Logging.Abstractions;
using MoveVN.Application.Common.Exceptions;
using MoveVN.Application.Common.Interfaces;
using MoveVN.Application.Common.Models;
using MoveVN.Application.Modules.Bookings.DTOs;
using MoveVN.Application.Modules.Bookings.Interfaces;
using MoveVN.Application.Modules.Bookings.Services;
using MoveVN.Application.Modules.DynamicPricing.DTOs;
using MoveVN.Application.Modules.DynamicPricing.Interfaces;
using MoveVN.Application.Modules.DriverLicenses.Interfaces;
using MoveVN.Application.Modules.Notifications.DTOs;
using MoveVN.Application.Modules.Notifications.Interfaces;
using MoveVN.Application.Modules.Promotions.DTOs;
using MoveVN.Application.Modules.Promotions.Interfaces;
using MoveVN.Application.Modules.Promotions.Services;
using MoveVN.Application.Modules.SystemConfigs.DTOs;
using MoveVN.Application.Modules.SystemConfigs.Interfaces;
using MoveVN.Domain.Entities;
using MoveVN.Infrastructure.Persistence;
using MoveVN.Infrastructure.Persistence.Repositories;
using MoveVN.Infrastructure.Persistence.Repositories.Bookings;
using MoveVN.Infrastructure.Persistence.Repositories.Disputes;

namespace MoveVN.Tests;

// End-to-end CreateAsync integration for flag-gated sponsor recording (Task A).
// Drives the REAL BookingService on Sqlite (real transactions): flag OFF writes
// no obligation row; flag ON records a Pending obligation in the SAME booking
// transaction; SYSTEM promos stay blocked by the guard; a retried duplicate
// request is stopped by the one-active-trip rule without leaking obligation rows.
// The SYSTEM/SHARED guard is NOT opened and no money moves in any test.
public class SponsorObligationBookingIntegrationTests
{
    private sealed class TxContext(DbContextOptions<AppDbContext> options) : AppDbContext(options)
    {
        protected override void OnModelCreating(ModelBuilder builder)
        {
            base.OnModelCreating(builder);
            Type[] allowed =
            [
                typeof(User), typeof(CustomerProfile), typeof(TrustScore), typeof(Review),
                typeof(Vehicle), typeof(VehicleBrand), typeof(VehicleModel),
                typeof(VehicleSurchargePolicy),
                typeof(Booking), typeof(BookingPricingDetail),
                typeof(BookingStatusHistory), typeof(BookingSurchargeTerm), typeof(BookingSurcharge),
                typeof(Payment),
                typeof(Promotion), typeof(PromotionUsage), typeof(SponsorObligation),
                typeof(SponsorBudgetCounter), typeof(SponsorBudgetReservation),
                typeof(BlockedDate), typeof(InspectionReport), typeof(PlatformFeeRule),
            ];
            foreach (var entity in builder.Model.GetEntityTypes().ToArray())
                if (!allowed.Contains(entity.ClrType))
                    builder.Ignore(entity.ClrType);
            builder.Entity<Vehicle>().Ignore(x => x.Brand).Ignore(x => x.Model).Ignore(x => x.Variant).Ignore(x => x.Area)
                .Ignore(x => x.Owner).Ignore(x => x.Pricing).Ignore(x => x.FeatureMappings).Ignore(x => x.SurchargePolicies);
            builder.Entity<Booking>().Ignore(x => x.PricingDetails);
        }
    }

    private sealed class FakeRiskScorer : IBookingRiskScorer
    {
        public BookingRiskResult Calculate(BookingRiskContext context)
            => new() { Score = 0, Level = "Low", Factors = [] };
    }

    private sealed class FakeNotifications : INotificationService
    {
        public Task<PagedResult<NotificationResponse>> GetMineAsync(bool? unreadOnly, int page, int pageSize, CancellationToken cancellationToken = default)
            => throw new NotSupportedException();
        public Task<NotificationUnreadCountResponse> GetUnreadCountAsync(CancellationToken cancellationToken = default)
            => throw new NotSupportedException();
        public Task<NotificationResponse> MarkAsReadAsync(long id, CancellationToken cancellationToken = default)
            => throw new NotSupportedException();
        public Task<MarkAllNotificationsReadResponse> MarkAllAsReadAsync(CancellationToken cancellationToken = default)
            => throw new NotSupportedException();
        public Task<NotificationResponse> CreateAsync(CreateNotificationRequest request, CancellationToken cancellationToken = default)
            => Task.FromResult(new NotificationResponse());
        public Task<BroadcastNotificationResponse> BroadcastAsync(BroadcastNotificationRequest request, CancellationToken cancellationToken = default)
            => throw new NotSupportedException();
    }

    private sealed class FakeLockService : IRedisLockService
    {
        public Task<RedisLock?> AcquireLockAsync(string lockKey, TimeSpan expiry, CancellationToken cancellationToken = default)
            => Task.FromResult<RedisLock?>(new RedisLock(lockKey, "test", DateTime.UtcNow));
        public Task ReleaseLockAsync(RedisLock lockObj, CancellationToken cancellationToken = default)
            => Task.CompletedTask;
    }

    private sealed class FakeConfigService(
        bool sponsorRecording,
        IReadOnlyDictionary<string, string>? values = null) : ISystemConfigService
    {
        private string? Value(string key)
            => values is not null && values.TryGetValue(key, out var value) ? value : null;

        public Task<IReadOnlyList<SystemConfigResponse>> GetAllAsync(CancellationToken cancellationToken = default)
            => throw new NotSupportedException();
        public Task<IReadOnlyList<SystemConfigResponse>> UpdateAsync(UpdateSystemConfigRequest request, long? updatedBy, CancellationToken cancellationToken = default)
            => throw new NotSupportedException();
        public Task<string> GetStringAsync(string key, string fallback, CancellationToken cancellationToken = default)
            => Task.FromResult(Value(key) ?? fallback);
        public Task<int> GetIntAsync(string key, int fallback, CancellationToken cancellationToken = default)
            => Task.FromResult(Value(key) is { } value && int.TryParse(value, out var parsed) ? parsed : fallback);
        public Task<decimal> GetDecimalAsync(string key, decimal fallback, CancellationToken cancellationToken = default)
        {
            if (Value(key) is { } value)
                return Task.FromResult(decimal.TryParse(value, System.Globalization.NumberStyles.Number,
                    System.Globalization.CultureInfo.InvariantCulture, out var parsed) ? parsed : fallback);
            return Task.FromResult(key == SystemConfigKeys.PlatformFeePercent ? 10m : fallback);
        }
        public Task<bool> GetBoolAsync(string key, bool fallback, CancellationToken cancellationToken = default)
        {
            if (Value(key) is { } value)
                return Task.FromResult(bool.TryParse(value, out var parsed) ? parsed : fallback);
            return Task.FromResult(key == SystemConfigKeys.SponsorObligationRecording ? sponsorRecording : fallback);
        }
    }

    private sealed class FakeLicenseRepo : ICustomerDriverLicenseRepository
    {
        public Task<List<CustomerDriverLicense>> GetByUserIdAsync(long userId, CancellationToken cancellationToken = default)
            => Task.FromResult(new List<CustomerDriverLicense>());
        public Task<CustomerDriverLicense?> GetByUserIdAndVehicleTypeAsync(long userId, string vehicleType, CancellationToken cancellationToken = default)
            => Task.FromResult<CustomerDriverLicense?>(new CustomerDriverLicense { UserId = userId, VehicleType = vehicleType });
        public Task<bool> HasAnyVerifiedAsync(long userId, CancellationToken cancellationToken = default)
            => Task.FromResult(true);
        public Task AddAsync(CustomerDriverLicense license, CancellationToken cancellationToken = default)
            => throw new NotSupportedException();
        public void Update(CustomerDriverLicense license) => throw new NotSupportedException();
    }

    private sealed class FixedPricingService : IDynamicPricingService
    {
        public Task<PricingQuoteResponse> CreateQuoteAsync(long vehicleId, DateTime startDateTime, DateTime endDateTime, bool persistQuote = true, CancellationToken cancellationToken = default)
        {
            var days = new List<DailyPriceResponse>();
            for (var d = startDateTime.Date; d < endDateTime.Date; d = d.AddDays(1))
                days.Add(new DailyPriceResponse
                {
                    RentalDate = DateOnly.FromDateTime(d),
                    BasePrice = 500_000m,
                    FinalMultiplier = 1m,
                    FinalDailyPrice = 500_000m,
                    AppliedRuleNames = [],
                });
            return Task.FromResult(new PricingQuoteResponse
            {
                QuoteId = "Q-TEST",
                VehicleId = vehicleId,
                StartDateTime = startDateTime,
                EndDateTime = endDateTime,
                DailyPrices = days,
                TotalDynamicPrice = 1_000_000m,
                RentalDays = days.Count,
                AverageDailyPrice = 500_000m,
                ExpiresAt = DateTime.UtcNow.AddMinutes(10),
            });
        }

        public Task<IReadOnlyDictionary<long, PricingQuoteResponse>> CreateQuotesBulkAsync(IReadOnlyCollection<long> vehicleIds, DateTime startDateTime, DateTime endDateTime, CancellationToken cancellationToken = default)
            => throw new NotSupportedException();
        public Task<PricingQuoteResponse?> GetQuoteAsync(string quoteId, CancellationToken cancellationToken = default)
            => Task.FromResult<PricingQuoteResponse?>(null);
        public Task InvalidateAsync(long vehicleId, int? areaId, string vehicleType, DateTime startDateTime, DateTime endDateTime, CancellationToken cancellationToken = default)
            => Task.CompletedTask;
    }

    private sealed class Fixture : IAsyncDisposable
    {
        private readonly SqliteConnection _connection = new("Data Source=:memory:");
        public AppDbContext Db { get; private set; } = null!;
        private readonly bool _sponsorRecording;
        private readonly IReadOnlyDictionary<string, string>? _config;

        private Fixture(bool sponsorRecording, IReadOnlyDictionary<string, string>? config)
        {
            _sponsorRecording = sponsorRecording;
            _config = config;
        }

        public ISystemConfigService Config => new FakeConfigService(_sponsorRecording, _config);

        public BookingService NewService(
            AppDbContext? context = null,
            ISponsorObligationService? sponsorService = null,
            ISystemConfigService? configService = null)
        {
            var ctx = context ?? Db;
            return new BookingService(
                new BookingRepository(ctx),
                null!,
                new UserRepository(ctx, null!),
                new FakeRiskScorer(),
                new FakeNotifications(),
                new FakeLockService(),
                new FakeLicenseRepo(),
                new FakeDisputeBookingWalletService(),
                new DisputeRepository(ctx),
                null!,
                new VehicleCatalogRepository(ctx),
                new PromotionRepository(ctx),
                configService ?? Config,
                NullLogger<BookingService>.Instance,
                new FixedPricingService(),
                null!,
                new AuditLogRepository(ctx),
                new NoopAuditLogService(),
                sponsorService ?? new SponsorObligationService(
                    new SponsorObligationRepository(ctx),
                    new PromotionRepository(ctx),
                    new PaymentRepository(ctx),
                    budgetRepo: new SponsorBudgetRepository(ctx)),
                sponsorObligationRepo: new SponsorObligationRepository(ctx),
                sponsorBudgetRepo: new SponsorBudgetRepository(ctx));
        }

        public PromotionService NewPromotionService() => new(
            new PromotionRepository(Db),
            pricingService: null,
            systemConfigService: Config,
            sponsorBudgetRepo: new SponsorBudgetRepository(Db),
            sponsorObligationRepo: new SponsorObligationRepository(Db));

        public static async Task<Fixture> CreateAsync(
            bool sponsorRecording,
            IReadOnlyDictionary<string, string>? config = null)
        {
            var fx = new Fixture(sponsorRecording, config);
            await fx._connection.OpenAsync();
            fx.Db = new TxContext(new DbContextOptionsBuilder<AppDbContext>().UseSqlite(fx._connection).Options);
            await fx.Db.Database.EnsureCreatedAsync();

            fx.Db.Users.AddRange(
                new User { Id = 4, Email = "owner@example.com", FullName = "Chu xe", Phone = "0901111222", Status = "Active", CreatedAt = DateTime.UtcNow },
                new User { Id = 3, Email = "customer@example.com", FullName = "Khach", Phone = "0903333444", Status = "Active", CreatedAt = DateTime.UtcNow });
            fx.Db.Set<CustomerProfile>().Add(new CustomerProfile { UserId = 3, NationalIdVerified = true, DriverLicenseVerified = true });
            fx.Db.Vehicles.AddRange(
                new Vehicle
                {
                    Id = 10, OwnerId = 4, VehicleType = "Motorbike", Status = "Approved",
                    DepositPercent = 100, SecurityRequiresDeposit = false,
                },
                new Vehicle
                {
                    Id = 11, OwnerId = 4, VehicleType = "Motorbike", Status = "Approved",
                    DepositPercent = 100, SecurityRequiresDeposit = false,
                });
            fx.Db.Promotions.AddRange(
                new Promotion
                {
                    Id = 7, Code = "OWNER200", Name = "Owner", DiscountType = "Fixed", DiscountValue = 200_000m,
                    VehicleType = "All", WhoBears = "Owner", OwnerId = 4,
                    StartAt = DateTime.UtcNow.AddDays(-1), MaxUsageCount = 100, UsageCount = 0,
                    IsActive = true, ApprovalStatus = "Approved", CreatedByRole = "Admin",
                },
                new Promotion
                {
                    Id = 8, Code = "SYS200", Name = "System", DiscountType = "Fixed", DiscountValue = 200_000m,
                    VehicleType = "All", WhoBears = "System",
                    StartAt = DateTime.UtcNow.AddDays(-1), MaxUsageCount = 100, UsageCount = 0,
                    IsActive = true, ApprovalStatus = "Approved", CreatedByRole = "Admin",
                },
                new Promotion
                {
                    Id = 9, Code = "SHARED200", Name = "Shared", DiscountType = "Fixed", DiscountValue = 200_000m,
                    VehicleType = "All", WhoBears = "Shared", OwnerBearsPercent = 50m,
                    StartAt = DateTime.UtcNow.AddDays(-1), MaxUsageCount = 100, UsageCount = 0,
                    IsActive = true, ApprovalStatus = "Approved", CreatedByRole = "Admin",
                });
            await fx.Db.SaveChangesAsync();
            return fx;
        }

        public CreateBookingRequest NewRequest(string code, long vehicleId = 10) => new()
        {
            VehicleId = vehicleId,
            StartDate = DateTime.UtcNow.AddDays(7),
            EndDate = DateTime.UtcNow.AddDays(9),
            PickupAddress = "Ha Noi",
            PickupLatitude = 21m,
            PickupLongitude = 105.8m,
            PromotionCode = code,
        };

        public async ValueTask DisposeAsync() => await _connection.DisposeAsync();
    }

    [Fact]
    public async Task FlagOff_WritesNoObligation_UsageStillRecorded()
    {
        await using var fx = await Fixture.CreateAsync(sponsorRecording: false);
        var svc = fx.NewService();

        var response = await svc.CreateAsync(fx.NewRequest("OWNER200"), 3, CancellationToken.None);

        // Request spans 2 calendar days but InputToUtc expands to day boundaries
        // (3 rental days -> 5% long-rental tier): 1M - 50k - 200k voucher = 750k.
        // Fee stays on the pre-voucher price: 10% x 950k = 95k.
        Assert.Equal(750_000m, response.TotalAmount);
        Assert.Equal(750_000m, response.DepositAmount);
        Assert.Equal(95_000m, response.PlatformFee);
        Assert.Equal(0, await fx.Db.Set<SponsorObligation>().CountAsync());
        var usage = await fx.Db.PromotionUsages.SingleAsync();
        Assert.Equal(200_000m, usage.OwnerPaidAmount);
        Assert.Equal(0m, usage.SystemPaidAmount);
    }

    [Fact]
    public async Task FlagOn_RecordsPendingObligation_InSameTransaction()
    {
        await using var fx = await Fixture.CreateAsync(sponsorRecording: true);
        var svc = fx.NewService();

        var response = await svc.CreateAsync(fx.NewRequest("OWNER200"), 3, CancellationToken.None);

        Assert.Equal("Pending", response.Status);
        var obligation = await fx.Db.Set<SponsorObligation>().SingleAsync();
        Assert.Equal(response.Id, obligation.BookingId);
        Assert.Equal(7L, obligation.PromotionId);
        Assert.Equal("Owner", obligation.SponsorType);
        Assert.Equal(200_000m, obligation.DiscountAmount);
        Assert.Equal(0m, obligation.ObligatedAmount);
        Assert.Equal(0m, obligation.PaidAmount);
        Assert.Equal("Pending", obligation.Status);
        Assert.Equal($"sponsor_obligation_{response.Id}", obligation.IdempotencyKey);
    }

    [Fact]
    public async Task SystemPromo_RemainsBlocked_NoRowsWritten()
    {
        await using var fx = await Fixture.CreateAsync(sponsorRecording: true);
        var svc = fx.NewService();

        await Assert.ThrowsAsync<ValidationException>(() =>
            svc.CreateAsync(fx.NewRequest("SYS200"), 3, CancellationToken.None));

        Assert.Equal(0, await fx.Db.Bookings.CountAsync());
        Assert.Equal(0, await fx.Db.PromotionUsages.CountAsync());
        Assert.Equal(0, await fx.Db.Set<SponsorObligation>().CountAsync());
    }

    [Fact]
    public async Task Retry_SameRequest_BlockedByActiveTripRule_WithoutLeakingObligation()
    {
        await using var fx = await Fixture.CreateAsync(sponsorRecording: true);
        var svc = fx.NewService();

        await svc.CreateAsync(fx.NewRequest("OWNER200"), 3, CancellationToken.None);

        // Khách vừa tạo xong chuyến Pending → luật 1 chuyến active mỗi tài khoản
        // chặn lần gửi lại trước cả kiểm tra trùng lịch; không tạo thêm booking
        // hay obligation nào.
        var ex = await Assert.ThrowsAsync<ValidationException>(() =>
            svc.CreateAsync(fx.NewRequest("OWNER200"), 3, CancellationToken.None));
        Assert.Contains(ex.Errors, e => e.Contains("chưa hoàn tất"));

        Assert.Equal(1, await fx.Db.Bookings.CountAsync());
        Assert.Equal(1, await fx.Db.Set<SponsorObligation>().CountAsync());
    }

    [Fact]
    public async Task ObligationWriteFailure_RollsBackBookingAtomically()
    {
        await using var fx = await Fixture.CreateAsync(sponsorRecording: true);
        var svc = fx.NewService(sponsorService: new ThrowingSponsorObligationService());

        await Assert.ThrowsAsync<ValidationException>(() =>
            svc.CreateAsync(fx.NewRequest("OWNER200"), 3, CancellationToken.None));

        // The obligation write fails inside the same transaction, so the
        // booking, usage and status history rows must all roll back together.
        Assert.Equal(0, await fx.Db.Bookings.CountAsync());
        Assert.Equal(0, await fx.Db.PromotionUsages.CountAsync());
        Assert.Equal(0, await fx.Db.Set<SponsorObligation>().CountAsync());
        Assert.Equal(0, await fx.Db.Set<BookingStatusHistory>().CountAsync());
    }

    [Fact]
    public async Task TwoOwnerBookings_EachGetsItsOwnObligation()
    {
        await using var fx = await Fixture.CreateAsync(sponsorRecording: true);
        // Luật 1 chuyến active mỗi tài khoản: booking thứ 2 phải đến từ khách khác.
        fx.Db.Users.Add(new User
        {
            Id = 5, Email = "customer2@example.com", FullName = "Khach 2",
            Phone = "0905555666", Status = "Active", CreatedAt = DateTime.UtcNow,
        });
        fx.Db.Set<CustomerProfile>().Add(new CustomerProfile
        {
            UserId = 5, NationalIdVerified = true, DriverLicenseVerified = true,
        });
        await fx.Db.SaveChangesAsync();
        var svc = fx.NewService();

        var first = await svc.CreateAsync(fx.NewRequest("OWNER200", vehicleId: 10), 3, CancellationToken.None);
        var second = await svc.CreateAsync(fx.NewRequest("OWNER200", vehicleId: 11), 5, CancellationToken.None);

        Assert.NotEqual(first.Id, second.Id);
        var obligations = await fx.Db.Set<SponsorObligation>().OrderBy(o => o.Id).ToListAsync();
        Assert.Equal(2, obligations.Count);
        Assert.Equal(new[] { first.Id, second.Id }, obligations.Select(o => o.BookingId).ToArray());
        Assert.Equal($"sponsor_obligation_{first.Id}", obligations[0].IdempotencyKey);
        Assert.Equal($"sponsor_obligation_{second.Id}", obligations[1].IdempotencyKey);
        Assert.Equal(2, await fx.Db.PromotionUsages.CountAsync());
    }

    [Fact]
    public async Task VoucherExceedingOrderTotal_IsRejected_NoRowsWritten()
    {
        await using var fx = await Fixture.CreateAsync(sponsorRecording: true);
        fx.Db.Promotions.Add(new Promotion
        {
            Id = 50, Code = "HUGE", Name = "Huge", DiscountType = "Fixed", DiscountValue = 5_000_000m,
            VehicleType = "All", WhoBears = "Owner", OwnerId = 4,
            StartAt = DateTime.UtcNow.AddDays(-1), MaxUsageCount = 100, UsageCount = 0,
            IsActive = true, ApprovalStatus = "Approved", CreatedByRole = "Admin",
        });
        await fx.Db.SaveChangesAsync();
        var svc = fx.NewService();

        await Assert.ThrowsAsync<ValidationException>(() =>
            svc.CreateAsync(fx.NewRequest("HUGE"), 3, CancellationToken.None));

        Assert.Equal(0, await fx.Db.Bookings.CountAsync());
        Assert.Equal(0, await fx.Db.PromotionUsages.CountAsync());
        Assert.Equal(0, await fx.Db.Set<SponsorObligation>().CountAsync());
    }

    // ---- shared eligibility: an owner-funded voucher the owner has NOT approved ----
    // Regression: OWNER/SHARED vouchers are created as "Pending", and creation used
    // to have no approval check at all, so a customer could spend a discount the
    // owner never approved (the owner pays it). Creation must match preview.

    [Theory]
    [InlineData("Pending")]
    [InlineData("Rejected")]
    public async Task UnapprovedOwnerVoucher_IsRejected_NoRowsWritten(string approvalStatus)
    {
        await using var fx = await Fixture.CreateAsync(sponsorRecording: true);
        fx.Db.Promotions.Add(new Promotion
        {
            Id = 60, Code = "UNAPPROVED200", Name = "Unapproved", DiscountType = "Fixed", DiscountValue = 200_000m,
            VehicleType = "All", WhoBears = "Owner", OwnerId = 4,
            StartAt = DateTime.UtcNow.AddDays(-1), MaxUsageCount = 100, UsageCount = 0,
            IsActive = true, ApprovalStatus = approvalStatus, CreatedByRole = "Owner",
        });
        await fx.Db.SaveChangesAsync();
        var svc = fx.NewService();

        await Assert.ThrowsAsync<ValidationException>(() =>
            svc.CreateAsync(fx.NewRequest("UNAPPROVED200"), 3, CancellationToken.None));

        // Nothing may be written: no booking, no quota consumption, no obligation.
        Assert.Equal(0, await fx.Db.Bookings.CountAsync());
        Assert.Equal(0, await fx.Db.PromotionUsages.CountAsync());
        Assert.Equal(0, await fx.Db.Set<SponsorObligation>().CountAsync());
        Assert.Equal(0, (await fx.Db.Promotions.AsNoTracking().SingleAsync(p => p.Id == 60)).UsageCount);
    }

    [Fact]
    public async Task ExhaustedOwnerVoucher_IsRejected_NoRowsWritten()
    {
        await using var fx = await Fixture.CreateAsync(sponsorRecording: true);
        fx.Db.Promotions.Add(new Promotion
        {
            Id = 61, Code = "USEDUP200", Name = "Used up", DiscountType = "Fixed", DiscountValue = 200_000m,
            VehicleType = "All", WhoBears = "Owner", OwnerId = 4,
            StartAt = DateTime.UtcNow.AddDays(-1), MaxUsageCount = 1, UsageCount = 1,
            IsActive = true, ApprovalStatus = "Approved", CreatedByRole = "Admin",
        });
        await fx.Db.SaveChangesAsync();
        var svc = fx.NewService();

        var error = await Assert.ThrowsAsync<ValidationException>(() =>
            svc.CreateAsync(fx.NewRequest("USEDUP200"), 3, CancellationToken.None));

        Assert.Contains("hết lượt", string.Join(" ", error.Errors));
        Assert.Equal(0, await fx.Db.Bookings.CountAsync());
        Assert.Equal(0, await fx.Db.PromotionUsages.CountAsync());
    }

    // ---- Issue #4: sponsor limits are mandatory; 0 is never "unlimited" ----
    // Vouchers 8/9 (SYSTEM/SHARED) are inserted when the fixture is created, i.e.
    // BEFORE the booking. An invalid limit at booking time must reject the booking
    // and write no reservation/obligation/usage.

    private static Dictionary<string, string> SponsorConfig(bool enabled, decimal budget, decimal cap) => new()
    {
        [SystemConfigKeys.SponsorSystemSharedEnabled] = enabled ? "true" : "false",
        [SystemConfigKeys.SponsorBudgetTotal] = budget.ToString(System.Globalization.CultureInfo.InvariantCulture),
        [SystemConfigKeys.SponsorMaxPerVoucher] = cap.ToString(System.Globalization.CultureInfo.InvariantCulture),
    };

    [Theory]
    [InlineData("SYS200", 0, 500_000)]
    [InlineData("SHARED200", 0, 500_000)]
    [InlineData("SYS200", 1_000_000, 0)]
    [InlineData("SHARED200", 1_000_000, 0)]
    [InlineData("SYS200", -1, 500_000)]
    [InlineData("SHARED200", 1_000_000, -1)]
    [InlineData("SYS200", 0, 0)]
    public async Task PreCreatedSponsoredVoucher_Rejected_WhenLimitsInvalid_NoSideEffects(
        string code, decimal budget, decimal cap)
    {
        await using var fx = await Fixture.CreateAsync(sponsorRecording: true, SponsorConfig(true, budget, cap));
        var svc = fx.NewService();

        var error = await Assert.ThrowsAsync<ValidationException>(() =>
            svc.CreateAsync(fx.NewRequest(code), 3, CancellationToken.None));

        Assert.Contains("lớn hơn 0", string.Join(" ", error.Errors));
        await AssertNoSponsorSideEffects(fx);
    }

    [Fact]
    public async Task MissingLimits_FallBackToZero_AndRejectSponsoredBooking()
    {
        // Only the flag is configured; the two limits are missing (GetDecimal falls
        // back to 0). Missing must fail closed exactly like an explicit 0.
        await using var fx = await Fixture.CreateAsync(sponsorRecording: true, new Dictionary<string, string>
        {
            [SystemConfigKeys.SponsorSystemSharedEnabled] = "true",
        });
        var svc = fx.NewService();

        var error = await Assert.ThrowsAsync<ValidationException>(() =>
            svc.CreateAsync(fx.NewRequest("SYS200"), 3, CancellationToken.None));

        Assert.Contains("lớn hơn 0", string.Join(" ", error.Errors));
        await AssertNoSponsorSideEffects(fx);
    }

    [Fact]
    public async Task Preview_and_Booking_Agree_WhenLimitsInvalid()
    {
        await using var fx = await Fixture.CreateAsync(sponsorRecording: true, SponsorConfig(true, 0m, 0m));

        var preview = await fx.NewPromotionService().ValidateAndCalculateAsync(new ApplyPromotionRequest
        {
            Code = "SYS200",
            VehicleId = 10,
            TotalAmount = 950_000m,
        }, customerId: 3, CancellationToken.None);

        Assert.False(preview.Success);
        Assert.Contains("lớn hơn 0", preview.Message);

        var svc = fx.NewService();
        var error = await Assert.ThrowsAsync<ValidationException>(() =>
            svc.CreateAsync(fx.NewRequest("SYS200"), 3, CancellationToken.None));

        Assert.Contains("lớn hơn 0", string.Join(" ", error.Errors));
        await AssertNoSponsorSideEffects(fx);
    }

    [Fact]
    public async Task FeatureOn_ValidLimits_SystemBooking_ReservesAndRecordsObligation()
    {
        await using var fx = await Fixture.CreateAsync(
            sponsorRecording: false, SponsorConfig(true, 1_000_000m, 500_000m));
        var svc = fx.NewService();

        var response = await svc.CreateAsync(fx.NewRequest("SYS200"), 3, CancellationToken.None);

        Assert.Equal(750_000m, response.TotalAmount);
        var usage = await fx.Db.PromotionUsages.SingleAsync();
        Assert.Equal(200_000m, usage.SystemPaidAmount);
        Assert.Equal(0m, usage.OwnerPaidAmount);

        var reservation = await fx.Db.Set<SponsorBudgetReservation>().SingleAsync();
        Assert.Equal(200_000m, reservation.Amount);
        Assert.Equal("Held", reservation.Status);
        Assert.Equal($"sponsor_budget_{response.Id}", reservation.IdempotencyKey);

        var counter = await fx.Db.Set<SponsorBudgetCounter>().SingleAsync();
        Assert.Equal(200_000m, counter.Committed);
        Assert.Equal(1_000_000m, counter.BudgetTotal);

        var obligation = await fx.Db.Set<SponsorObligation>().SingleAsync();
        Assert.Equal(200_000m, obligation.ObligatedAmount);
        Assert.Equal("Pending", obligation.Status);
    }

    [Fact]
    public async Task FeatureOn_ValidLimits_SharedBooking_UsesSystemShare()
    {
        await using var fx = await Fixture.CreateAsync(
            sponsorRecording: false, SponsorConfig(true, 1_000_000m, 500_000m));
        var svc = fx.NewService();

        await svc.CreateAsync(fx.NewRequest("SHARED200"), 3, CancellationToken.None);

        var usage = await fx.Db.PromotionUsages.SingleAsync();
        Assert.Equal(100_000m, usage.SystemPaidAmount);
        Assert.Equal(100_000m, usage.OwnerPaidAmount);

        var reservation = await fx.Db.Set<SponsorBudgetReservation>().SingleAsync();
        Assert.Equal(100_000m, reservation.Amount);
        Assert.Equal(100_000m, (await fx.Db.Set<SponsorBudgetCounter>().SingleAsync()).Committed);
    }

    [Fact]
    public async Task FeatureOn_ValidLimits_ButBudgetExhausted_RejectsWithoutSideEffects()
    {
        await using var fx = await Fixture.CreateAsync(
            sponsorRecording: true, SponsorConfig(true, 1_000_000m, 500_000m));

        var periodKey = SponsorBudgetGate.PeriodKey(DateTime.UtcNow, 30);
        fx.Db.Set<SponsorBudgetCounter>().Add(new SponsorBudgetCounter
        {
            PeriodKey = periodKey,
            BudgetTotal = 1_000_000m,
            Committed = 950_000m,
            UpdatedAt = DateTime.UtcNow,
        });
        await fx.Db.SaveChangesAsync();

        var svc = fx.NewService();
        var error = await Assert.ThrowsAsync<ValidationException>(() =>
            svc.CreateAsync(fx.NewRequest("SYS200"), 3, CancellationToken.None));

        Assert.Contains("khong du", string.Join(" ", error.Errors));
        Assert.Equal(0, await fx.Db.Bookings.CountAsync());
        Assert.Equal(0, await fx.Db.PromotionUsages.CountAsync());
        Assert.Equal(0, await fx.Db.Set<SponsorObligation>().CountAsync());
        Assert.Equal(0, await fx.Db.Set<SponsorBudgetReservation>().CountAsync());

        fx.Db.ChangeTracker.Clear();
        Assert.Equal(950_000m, (await fx.Db.Set<SponsorBudgetCounter>().SingleAsync()).Committed);
        Assert.Equal(0, (await fx.Db.Promotions.AsNoTracking().SingleAsync(p => p.Id == 8)).UsageCount);
    }

    [Fact]
    public async Task ConfigTurningInvalidInsideTransaction_RollsBackBooking()
    {
        // Simulates a concurrent admin update between the pre-check and the booking
        // transaction: the first budget read is valid, the in-transaction re-check
        // sees 0. Nothing may be committed.
        await using var fx = await Fixture.CreateAsync(sponsorRecording: true);
        var svc = fx.NewService(configService: new FlakyBudgetConfig());

        var error = await Assert.ThrowsAsync<ValidationException>(() =>
            svc.CreateAsync(fx.NewRequest("SYS200"), 3, CancellationToken.None));

        Assert.Contains("lớn hơn 0", string.Join(" ", error.Errors));
        await AssertNoSponsorSideEffects(fx);
    }

    [Theory]
    [InlineData("OWNER200")]
    [InlineData("")] // no voucher at all
    public async Task FeatureOff_ZeroLimits_NonSponsoredFlowsStillWork(string code)
    {
        await using var fx = await Fixture.CreateAsync(
            sponsorRecording: false, SponsorConfig(enabled: false, budget: 0m, cap: 0m));
        var svc = fx.NewService();

        var response = await svc.CreateAsync(fx.NewRequest(code), 3, CancellationToken.None);

        Assert.Equal("Pending", response.Status);
        Assert.Equal(0, await fx.Db.Set<SponsorObligation>().CountAsync());
        Assert.Equal(0, await fx.Db.Set<SponsorBudgetReservation>().CountAsync());
        Assert.Equal(string.IsNullOrEmpty(code) ? 0 : 1, await fx.Db.PromotionUsages.CountAsync());
    }

    [Fact]
    public async Task OwnerVoucher_StillWorks_WhenSponsorFeatureOnWithInvalidLimits()
    {
        // OWNER vouchers have zero platform share and never reach the sponsor gate.
        await using var fx = await Fixture.CreateAsync(
            sponsorRecording: false, SponsorConfig(true, 0m, 0m));
        var svc = fx.NewService();

        var response = await svc.CreateAsync(fx.NewRequest("OWNER200"), 3, CancellationToken.None);

        Assert.Equal(750_000m, response.TotalAmount);
        Assert.Equal(0, await fx.Db.Set<SponsorObligation>().CountAsync());
        Assert.Equal(0, await fx.Db.Set<SponsorBudgetReservation>().CountAsync());
    }

    private static async Task AssertNoSponsorSideEffects(Fixture fx)
    {
        Assert.Equal(0, await fx.Db.Bookings.CountAsync());
        Assert.Equal(0, await fx.Db.PromotionUsages.CountAsync());
        Assert.Equal(0, await fx.Db.Set<SponsorObligation>().CountAsync());
        Assert.Equal(0, await fx.Db.Set<SponsorBudgetReservation>().CountAsync());
        Assert.Equal(0m, (await fx.Db.Set<SponsorBudgetCounter>().ToListAsync()).Sum(c => c.Committed));
        Assert.All(await fx.Db.Promotions.AsNoTracking().ToListAsync(), p => Assert.Equal(0, p.UsageCount));
    }

    private sealed class FlakyBudgetConfig : ISystemConfigService
    {
        private int _budgetReads;

        public Task<IReadOnlyList<SystemConfigResponse>> GetAllAsync(CancellationToken cancellationToken = default)
            => throw new NotSupportedException();
        public Task<IReadOnlyList<SystemConfigResponse>> UpdateAsync(UpdateSystemConfigRequest request, long? updatedBy, CancellationToken cancellationToken = default)
            => throw new NotSupportedException();
        public Task<string> GetStringAsync(string key, string fallback, CancellationToken cancellationToken = default)
            => Task.FromResult(fallback);
        public Task<int> GetIntAsync(string key, int fallback, CancellationToken cancellationToken = default)
            => Task.FromResult(fallback);
        public Task<decimal> GetDecimalAsync(string key, decimal fallback, CancellationToken cancellationToken = default)
        {
            if (key == SystemConfigKeys.SponsorBudgetTotal)
            {
                // First read (pre-check) is valid; the transaction re-check sees 0.
                return Task.FromResult(Interlocked.Increment(ref _budgetReads) == 1 ? 1_000_000m : 0m);
            }
            if (key == SystemConfigKeys.SponsorMaxPerVoucher)
                return Task.FromResult(500_000m);
            return Task.FromResult(key == SystemConfigKeys.PlatformFeePercent ? 10m : fallback);
        }
        public Task<bool> GetBoolAsync(string key, bool fallback, CancellationToken cancellationToken = default)
        {
            if (key == SystemConfigKeys.SponsorSystemSharedEnabled)
                return Task.FromResult(true);
            if (key == SystemConfigKeys.SponsorObligationRecording)
                return Task.FromResult(true);
            return Task.FromResult(fallback);
        }
    }

    private sealed class ThrowingSponsorObligationService : ISponsorObligationService
    {
        public Task<SponsorObligation> RecordObligationAsync(
            long bookingId, long promotionId, string sponsorType, decimal discountAmount,
            decimal systemShare, string idempotencyKey, CancellationToken ct = default)
            => throw new ValidationException(["forced failure for rollback test"]);

        public Task<SponsorObligation?> GetByIdempotencyKeyAsync(string idempotencyKey, CancellationToken ct = default)
            => throw new NotSupportedException();

        public Task<BookingSponsorStatement> GetBookingStatementAsync(long bookingId, CancellationToken ct = default)
            => throw new NotSupportedException();

        public Task<MoveVN.Application.Modules.Promotions.DTOs.SponsorBudgetSnapshot> GetBudgetSnapshotAsync(CancellationToken ct = default)
            => throw new NotSupportedException();
    }
}
