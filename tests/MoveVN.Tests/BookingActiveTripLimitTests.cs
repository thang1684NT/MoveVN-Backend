using FluentAssertions;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Logging.Abstractions;
using MoveVN.Application.Common.Exceptions;
using MoveVN.Application.Common.Interfaces;
using MoveVN.Application.Common.Models;
using MoveVN.Application.Modules.Bookings.DTOs;
using MoveVN.Application.Modules.Bookings.Interfaces;
using MoveVN.Application.Modules.Bookings.Services;
using MoveVN.Application.Modules.DriverLicenses.Interfaces;
using MoveVN.Application.Modules.DynamicPricing.DTOs;
using MoveVN.Application.Modules.DynamicPricing.Interfaces;
using MoveVN.Application.Modules.Notifications.DTOs;
using MoveVN.Application.Modules.Notifications.Interfaces;
using MoveVN.Domain.Entities;
using MoveVN.Infrastructure.Persistence;
using MoveVN.Infrastructure.Persistence.Repositories;
using MoveVN.Infrastructure.Persistence.Repositories.Bookings;
using MoveVN.Infrastructure.Persistence.Repositories.Disputes;
using Xunit;

namespace MoveVN.Tests;

// Luật: mỗi tài khoản chỉ được giữ 1 chuyến chưa hoàn tất. Các trạng thái khác
// Completed/Cancelled/Rejected đều chặn đặt mới; chỉ 3 trạng thái kết thúc đó
// mới cho đặt tiếp. Check chạy dưới lock booking:customer:{id} để chống race.
public class BookingActiveTripLimitTests
{
    private const long CustomerId = 461;
    private const long OwnerId = 462;
    private const long VehicleId = 91;

    private sealed class FakeRiskScorer : IBookingRiskScorer
    {
        public BookingRiskResult Calculate(BookingRiskContext context)
            => new() { Score = 0, Level = "Low", Factors = [] };
    }

    private sealed class FakeNotifications : INotificationService
    {
        public Task<PagedResult<NotificationResponse>> GetMineAsync(bool? unreadOnly, int page, int pageSize, CancellationToken cancellationToken = default, string? lang = null, string? category = null)
            => throw new NotSupportedException();
        public Task<NotificationUnreadCountResponse> GetUnreadCountAsync(CancellationToken cancellationToken = default)
            => throw new NotSupportedException();
        public Task<NotificationResponse> MarkAsReadAsync(long id, CancellationToken cancellationToken = default, string? lang = null)
            => throw new NotSupportedException();
        public Task<MarkAllNotificationsReadResponse> MarkAllAsReadAsync(CancellationToken cancellationToken = default)
            => throw new NotSupportedException();
        public Task<NotificationResponse> CreateAsync(CreateNotificationRequest request, CancellationToken cancellationToken = default)
            => Task.FromResult(new NotificationResponse());
        public Task<BroadcastNotificationResponse> BroadcastAsync(BroadcastNotificationRequest request, CancellationToken cancellationToken = default)
            => throw new NotSupportedException();
    }

    private sealed class FakeLicenseRepo(CustomerDriverLicense? license = null) : ICustomerDriverLicenseRepository
    {
        public Task<List<CustomerDriverLicense>> GetByUserIdAsync(long userId, CancellationToken cancellationToken = default)
            => Task.FromResult(new List<CustomerDriverLicense>());
        public Task<CustomerDriverLicense?> GetByUserIdAndVehicleTypeAsync(long userId, string vehicleType, CancellationToken cancellationToken = default)
            => Task.FromResult<CustomerDriverLicense?>(license ?? new CustomerDriverLicense());
        public Task<List<CustomerDriverLicense>> GetWithMissingExpiryDateAsync(int take, CancellationToken cancellationToken = default)
            => Task.FromResult(new List<CustomerDriverLicense>());
        public Task<bool> HasAnyVerifiedAsync(long userId, CancellationToken cancellationToken = default)
            => Task.FromResult(true);
        public Task AddAsync(CustomerDriverLicense license, CancellationToken cancellationToken = default)
            => Task.CompletedTask;
        public void Update(CustomerDriverLicense license)
        {
        }
    }

    // Sentinel: nếu request đi qua được guard active-booking thì flow sẽ tới
    // bước tạo quote động và nổ ở đây — chứng tỏ không bị chặn nhầm.
    private sealed class StopPricingService : IDynamicPricingService
    {
        public Task<PricingQuoteResponse> CreateQuoteAsync(long vehicleId, DateTime startDateTime, DateTime endDateTime, bool persistQuote = true, CancellationToken cancellationToken = default)
            => throw new NotSupportedException("STOP_QUOTE");
        public Task<IReadOnlyDictionary<long, PricingQuoteResponse>> CreateQuotesBulkAsync(IReadOnlyCollection<long> vehicleIds, DateTime startDateTime, DateTime endDateTime, CancellationToken cancellationToken = default)
            => throw new NotSupportedException();
        public Task<PricingQuoteResponse?> GetQuoteAsync(string quoteId, CancellationToken cancellationToken = default)
            => Task.FromResult<PricingQuoteResponse?>(null);
        public Task InvalidateAsync(long vehicleId, int? areaId, string vehicleType, DateTime startDateTime, DateTime endDateTime, CancellationToken cancellationToken = default)
            => Task.CompletedTask;
    }

    private sealed class RecordingRedisLockService : IRedisLockService
    {
        public List<string> Acquired { get; } = [];
        public List<string> Released { get; } = [];

        public Task<RedisLock?> AcquireLockAsync(string lockKey, TimeSpan expiry, CancellationToken cancellationToken = default)
        {
            Acquired.Add(lockKey);
            return Task.FromResult<RedisLock?>(new RedisLock(lockKey, "test", DateTime.UtcNow));
        }

        public Task ReleaseLockAsync(RedisLock lockObj, CancellationToken cancellationToken = default)
        {
            Released.Add(lockObj.Key);
            return Task.CompletedTask;
        }
    }

    private static (BookingService Service, RecordingRedisLockService Locks) CreateService(string existingBookingStatus, CustomerDriverLicense? license = null)
    {
        var options = new DbContextOptionsBuilder<AppDbContext>()
            .UseInMemoryDatabase(Guid.NewGuid().ToString())
            // Đây là test luồng nghiệp vụ; rollback transaction cần bộ test PostgreSQL.
            .ConfigureWarnings(w => w.Ignore(Microsoft.EntityFrameworkCore.Diagnostics.InMemoryEventId.TransactionIgnoredWarning))
            .Options;
        var context = new AppDbContext(options);

        context.Users.Add(new User
        {
            Id = CustomerId,
            Email = "customer@example.com",
            FullName = "Khach Hang",
            Phone = "0901000000",
            Status = "Active",
            CreatedAt = DateTime.UtcNow,
        });
        context.CustomerProfiles.Add(new CustomerProfile
        {
            UserId = CustomerId,
            NationalIdVerified = true,
            DriverLicenseVerified = true,
        });
        context.Users.Add(new User { Id = OwnerId, Status = "Active" });
        context.Vehicles.Add(new Vehicle
        {
            Id = VehicleId,
            OwnerId = OwnerId,
            Status = "Approved",
            VehicleType = "Motorbike",
        });

        // Booking cũ của khách: xe khác + ngày xa để không dính overlap với request mới.
        context.Bookings.Add(new Booking
        {
            Id = 900,
            BookingCode = "BK-SEED",
            CustomerId = CustomerId,
            OwnerId = OwnerId,
            VehicleId = 92,
            StartDate = DateTime.UtcNow.AddDays(10),
            EndDate = DateTime.UtcNow.AddDays(12),
            TotalDays = 2,
            Status = existingBookingStatus,
            EscrowStatus = "None",
            CreatedAt = DateTime.UtcNow,
            UpdatedAt = DateTime.UtcNow,
        });
        context.SaveChanges();

        var locks = new RecordingRedisLockService();
        var service = new BookingService(
            new BookingRepository(context),
            null!,
            new UserRepository(context, null!),
            new FakeRiskScorer(),
            new FakeNotifications(),
            locks,
            new FakeLicenseRepo(license),
            new FakeDisputeBookingWalletService(),
            new DisputeRepository(context),
            null!,
            null!,
            null!,
            null!,
            NullLogger<BookingService>.Instance,
            new StopPricingService(),
            null!,
            new AuditLogRepository(context),
            new NoopAuditLogService());

        return (service, locks);
    }

    private static CreateBookingRequest NewRequest()
        => new()
        {
            VehicleId = VehicleId,
            StartDate = DateTime.UtcNow.AddDays(2),
            EndDate = DateTime.UtcNow.AddDays(4),
            PickupAddress = "Ha Noi",
            PickupLatitude = 21.0m,
            PickupLongitude = 105.0m,
        };

    [Fact]
    public async Task CreateAsync_ExpiredLicenseIsRejectedBeforeLocksOrPricing()
    {
        var (service, locks) = CreateService("Completed", new CustomerDriverLicense
        {
            VehicleType = "Motorbike",
            LicenseExpiryDate = MoveVN.Application.Common.Helpers.DriverLicenseExpiryRules.TodayVietnam().AddDays(-1),
            LicenseExpiryStatus = "FixedDate"
        });
        var ex = await Assert.ThrowsAsync<AppException>(() => service.CreateAsync(NewRequest(), CustomerId));
        ex.ErrorCode.Should().BeSameAs(MoveVN.Application.Common.Errors.ErrorCode.DRIVER_LICENSE_EXPIRED);
        locks.Acquired.Should().BeEmpty();
    }

    [Theory]
    [InlineData("Pending")]
    [InlineData("Approved")]
    [InlineData("DepositPaid")]
    [InlineData("InProgress")]
    [InlineData("Returning")]
    [InlineData("Returned")]
    public async Task CreateAsync_WithActiveBooking_Blocks(string existingStatus)
    {
        var (service, locks) = CreateService(existingStatus);

        var act = async () => await service.CreateAsync(NewRequest(), CustomerId);

        (await act.Should().ThrowAsync<ValidationException>()).Which
            .Errors.Should().Contain(e => e.Contains("chưa hoàn tất"));

        locks.Acquired.Should().Contain($"booking:customer:{CustomerId}");
        locks.Released.Should().Contain($"booking:customer:{CustomerId}");
        locks.Released.Should().Contain($"booking:vehicle:{VehicleId}");
    }

    [Theory]
    [InlineData("Completed")]
    [InlineData("Cancelled")]
    [InlineData("Rejected")]
    public async Task CreateAsync_WithOnlyTerminalBookings_AllowsNewBooking(string existingStatus)
    {
        var (service, _) = CreateService(existingStatus);

        var act = async () => await service.CreateAsync(NewRequest(), CustomerId);

        // Không bị chặn bởi luật active: flow chạy tiếp tới bước tạo quote và
        // dừng tại sentinel thay vì ném lỗi "chuyến chưa hoàn tất".
        (await act.Should().ThrowAsync<NotSupportedException>()).Which
            .Message.Should().Contain("STOP_QUOTE");
    }
}
