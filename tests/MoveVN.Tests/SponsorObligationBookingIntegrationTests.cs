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
// request fails on overlap without leaking obligation rows.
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

    private sealed class FakeConfigService(bool sponsorRecording) : ISystemConfigService
    {
        public Task<IReadOnlyList<SystemConfigResponse>> GetAllAsync(CancellationToken cancellationToken = default)
            => throw new NotSupportedException();
        public Task<IReadOnlyList<SystemConfigResponse>> UpdateAsync(UpdateSystemConfigRequest request, long? updatedBy, CancellationToken cancellationToken = default)
            => throw new NotSupportedException();
        public Task<string> GetStringAsync(string key, string fallback, CancellationToken cancellationToken = default)
            => Task.FromResult(fallback);
        public Task<int> GetIntAsync(string key, int fallback, CancellationToken cancellationToken = default)
            => Task.FromResult(fallback);
        public Task<decimal> GetDecimalAsync(string key, decimal fallback, CancellationToken cancellationToken = default)
            => Task.FromResult(key == SystemConfigKeys.PlatformFeePercent ? 10m : fallback);
        public Task<bool> GetBoolAsync(string key, bool fallback, CancellationToken cancellationToken = default)
            => Task.FromResult(key == SystemConfigKeys.SponsorObligationRecording ? sponsorRecording : fallback);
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

        private Fixture(bool sponsorRecording) => _sponsorRecording = sponsorRecording;

        public BookingService NewService(AppDbContext? context = null, ISponsorObligationService? sponsorService = null)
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
                new FakeConfigService(_sponsorRecording),
                NullLogger<BookingService>.Instance,
                new FixedPricingService(),
                null!,
                new AuditLogRepository(ctx),
                new NoopAuditLogService(),
                sponsorService ?? new SponsorObligationService(
                    new SponsorObligationRepository(ctx),
                    new PromotionRepository(ctx),
                    new PaymentRepository(ctx)));
        }

        public static async Task<Fixture> CreateAsync(bool sponsorRecording)
        {
            var fx = new Fixture(sponsorRecording);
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
    public async Task Retry_SameRequest_FailsOverlap_WithoutLeakingObligation()
    {
        await using var fx = await Fixture.CreateAsync(sponsorRecording: true);
        var svc = fx.NewService();
        var request = fx.NewRequest("OWNER200");

        await svc.CreateAsync(request, 3, CancellationToken.None);
        await Assert.ThrowsAsync<AppException>(() =>
            svc.CreateAsync(fx.NewRequest("OWNER200"), 3, CancellationToken.None));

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
        var svc = fx.NewService();

        var first = await svc.CreateAsync(fx.NewRequest("OWNER200", vehicleId: 10), 3, CancellationToken.None);
        var second = await svc.CreateAsync(fx.NewRequest("OWNER200", vehicleId: 11), 3, CancellationToken.None);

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
