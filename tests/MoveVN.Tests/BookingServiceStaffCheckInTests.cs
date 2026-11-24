using FluentAssertions;
using System.Text.Json;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Logging.Abstractions;
using MoveVN.Application.Common.Exceptions;
using MoveVN.Application.Common.Interfaces;
using MoveVN.Application.Common.Models;
using MoveVN.Application.Modules.Bookings.DTOs;
using MoveVN.Application.Modules.Bookings.Interfaces;
using MoveVN.Application.Modules.Bookings.Services;
using MoveVN.Application.Modules.Contracts.DTOs;
using MoveVN.Application.Modules.Contracts.Interfaces;
using MoveVN.Application.Modules.Notifications.DTOs;
using MoveVN.Application.Modules.Notifications.Interfaces;
using MoveVN.Domain.Entities;
using MoveVN.Infrastructure.Persistence;
using MoveVN.Infrastructure.Persistence.Repositories;
using MoveVN.Infrastructure.Persistence.Repositories.Bookings;
using MoveVN.Infrastructure.Persistence.Repositories.Disputes;
using Xunit;

namespace MoveVN.Tests;

public partial class BookingServiceStaffCheckInTests
{
    private const long BookingId = 51;
    private const long OwnerId = 462;
    private const long CustomerId = 461;
    private const long StaffId = 781;

    private sealed class FakeBookingRiskScorer : IBookingRiskScorer
    {
        public BookingRiskResult Calculate(BookingRiskContext context)
            => new() { Score = 0, Level = "Low", Factors = [] };
    }

    private sealed class FakeNotificationService : INotificationService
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

    private sealed class FakeContractService : IContractService
    {
        public bool HasActive { get; set; }

        public Task<bool> HasActiveContractAsync(long bookingId, CancellationToken cancellationToken = default)
            => Task.FromResult(HasActive);

        public Task<Contract> CreateAsync(long bookingId, long createdBy, CancellationToken cancellationToken = default)
            => throw new NotSupportedException();
        public Task<Contract> CreateExtensionAsync(long previousContractId, int additionalDays, long createdBy, CancellationToken cancellationToken = default)
            => throw new NotSupportedException();
        public Task<bool> CancelPendingExtensionAsync(long contractId, string? reason, CancellationToken cancellationToken = default)
            => throw new NotSupportedException();
        public Task<bool> CancelPendingExtensionForBookingAsync(long bookingId, string? reason, CancellationToken cancellationToken = default)
            => throw new NotSupportedException();
        public Task SendForSigningAsync(long contractId, long senderId, CancellationToken cancellationToken = default)
            => throw new NotSupportedException();
        public Task SendViewOtpAsync(long contractId, long userId, string? ipAddress, CancellationToken cancellationToken = default)
            => throw new NotSupportedException();
        public Task<ContractContentDto> VerifyViewOtpAsync(long contractId, long userId, string otp, CancellationToken cancellationToken = default)
            => throw new NotSupportedException();
        public Task<ContractContentDto> GetContentWithGrantAsync(long contractId, long userId, CancellationToken cancellationToken = default)
            => throw new NotSupportedException();
        public Task<ContractContentDto> VerifyViewPinAsync(long contractId, long userId, string pinCode, CancellationToken cancellationToken = default)
            => throw new NotSupportedException();
        public Task EnsureViewGrantedAsync(long contractId, long userId, CancellationToken cancellationToken = default)
            => throw new NotSupportedException();
        public Task SendSignOtpAsync(long contractId, long userId, string? ipAddress, CancellationToken cancellationToken = default)
            => throw new NotSupportedException();
        public Task VerifySignOtpAsync(long contractId, long userId, string otp, string? ipAddress = null, CancellationToken cancellationToken = default)
            => throw new NotSupportedException();
        public Task<ContractContentDto> GetContentAsync(long contractId, CancellationToken cancellationToken = default)
            => throw new NotSupportedException();
        public Task<byte[]> ExportPdfAsync(long contractId, CancellationToken cancellationToken = default)
            => throw new NotSupportedException();
        public Task<Contract?> GetByIdAsync(long id, CancellationToken cancellationToken = default)
            => throw new NotSupportedException();
        public Task<List<Contract>> GetByBookingAsync(long bookingId, CancellationToken cancellationToken = default)
            => throw new NotSupportedException();
        public Task CancelLiveForBookingAsync(long bookingId, string reason, long? cancelledBy, CancellationToken cancellationToken = default)
            => throw new NotSupportedException();
        public Task CompleteLiveForBookingAsync(long bookingId, long? completedBy, CancellationToken cancellationToken = default)
            => Task.CompletedTask;
        public Task CancelContractAsync(long contractId, long cancelledBy, string reason, CancellationToken cancellationToken = default)
            => throw new NotSupportedException();
    }

    private sealed class FakeRedisLockService : IRedisLockService
    {
        public Task<RedisLock?> AcquireLockAsync(string lockKey, TimeSpan expiry, CancellationToken cancellationToken = default)
            => Task.FromResult<RedisLock?>(new RedisLock(lockKey, "test", DateTime.UtcNow));

        public Task ReleaseLockAsync(RedisLock lockObj, CancellationToken cancellationToken = default)
            => Task.CompletedTask;
    }

    private static (BookingService Service, AppDbContext Context, FakeContractService Contract) CreateService(
        string bookingStatus,
        bool hasInspectionReport,
        bool hasActiveContract,
        int startDateOffsetDays = -1,
        bool seedCheckOut = false,
        FakeDisputeBookingWalletService? wallet = null, AppDbContext? database = null,
        MoveVN.Application.Modules.SystemConfigs.Interfaces.ISystemConfigService? systemConfig = null)
    {
        var options = new DbContextOptionsBuilder<AppDbContext>()
            .UseInMemoryDatabase(Guid.NewGuid().ToString())
            // These are workflow tests; transaction rollback requires the PostgreSQL suite.
            .ConfigureWarnings(w => w.Ignore(Microsoft.EntityFrameworkCore.Diagnostics.InMemoryEventId.TransactionIgnoredWarning))
            .Options;
        var context = database ?? new AppDbContext(options);
        if (context.Database.IsNpgsql()) BookingPostgresFixture.SeedApprovedVehicleAsync(context, 91, OwnerId).GetAwaiter().GetResult();

        var customer = new User { Id = CustomerId, Email = "customer@example.com", FullName = "Khach Hang", Phone = "0901000000", Status = "Active", CreatedAt = DateTime.UtcNow };
        var booking = new Booking
        {
            Id = BookingId,
            BookingCode = "BK-CKI",
            CustomerId = CustomerId,
            OwnerId = OwnerId,
            VehicleId = 91,
            StartDate = DateTime.UtcNow.AddDays(startDateOffsetDays),
            EndDate = DateTime.UtcNow.AddDays(startDateOffsetDays + 3),
            TotalDays = 3,
            BasePrice = 1_500_000m,
            PlatformFee = 75_000m,
            DepositAmount = 300_000m,
            TotalAmount = 1_575_000m,
            PickupAddress = "Ha Noi",
            ReturnAddress = "Ha Noi",
            Status = bookingStatus,
            RiskScore = 0,
            CreatedAt = DateTime.UtcNow,
            UpdatedAt = DateTime.UtcNow,
            EscrowStatus = "None",
        };

        context.Users.Add(customer);
        context.Bookings.Add(booking);

        if (hasInspectionReport)
        {
            context.InspectionReports.Add(new InspectionReport
            {
                BookingId = BookingId,
                Type = "CheckIn",
                StaffId = StaffId,
                OdometerKm = 1000,
                FuelLevel = "Full",
                CreatedAt = DateTime.UtcNow,
            });
        }

        if (seedCheckOut)
        {
            context.InspectionReports.Add(new InspectionReport
            {
                BookingId = BookingId,
                Type = "CheckOut",
                StaffId = OwnerId,
                OdometerKm = 1200,
                FuelLevel = "Half",
                CreatedAt = DateTime.UtcNow,
            });
        }

        context.SaveChanges();

        var contractService = new FakeContractService { HasActive = hasActiveContract };

        // Cac dependency con lai khong duoc dung trong luong nay nen de null.
        var service = new BookingService(
            new BookingRepository(context),
            null!,
            new UserRepository(context, null!),
            new FakeBookingRiskScorer(),
            new FakeNotificationService(),
            new FakeRedisLockService(),
            null!,
            wallet ?? new FakeDisputeBookingWalletService(),
            new DisputeRepository(context),
            new CheckoutCloudinary(),
            new VehicleCatalogRepository(context),
            null!,
            systemConfig!,
            NullLogger<BookingService>.Instance,
            null!,
            contractService,
            new AuditLogRepository(context),
            new NoopAuditLogService());

        return (service, context, contractService);
    }

    [Fact]
    public async Task StaffConfirmCheckIn_RequiresConfirmedOrDepositPaid()
    {
        var (service, _, _) = CreateService("Pending", hasInspectionReport: true, hasActiveContract: true);

        var act = async () => await service.StaffConfirmCheckInAsync(BookingId, StaffId, "Ly do override");

        (await act.Should().ThrowAsync<ValidationException>()).Which
            .Errors.Should().Contain(e => e.Contains("check-in"));
    }

    [Fact]
    public async Task StaffConfirmCheckIn_RequiresOverrideReason()
    {
        var (service, _, _) = CreateService("DepositPaid", hasInspectionReport: true, hasActiveContract: false);

        var act = async () => await service.StaffConfirmCheckInAsync(BookingId, StaffId, "   ");

        (await act.Should().ThrowAsync<ValidationException>()).Which
            .Errors.Should().Contain(e => e.Contains("lý do"));
    }

    [Fact]
    public async Task StaffConfirmCheckIn_RequiresInspectionReport()
    {
        var (service, _, _) = CreateService("DepositPaid", hasInspectionReport: false, hasActiveContract: true);

        var act = async () => await service.StaffConfirmCheckInAsync(BookingId, StaffId, "Ly do");

        (await act.Should().ThrowAsync<ValidationException>()).Which
            .Errors.Should().Contain(e => e.Contains("biên bản"));
    }

    [Fact]
    public async Task StaffConfirmCheckIn_WithoutActiveContract_LogsOverrideAndProceeds()
    {
        var (service, context, _) = CreateService("DepositPaid", hasInspectionReport: true, hasActiveContract: false);

        var response = await service.StaffConfirmCheckInAsync(BookingId, StaffId, "Khach da den lay xe nhung chua ky hop dong");

        response.Status.Should().Be("InProgress");

        var audit = await context.AuditLogs.AsNoTracking().SingleAsync();
        audit.ActorId.Should().Be(StaffId);
        audit.Action.Should().Be("CheckInOverrideWithoutActiveContract");
        audit.EntityId.Should().Be(BookingId);
        audit.OldValue.Should().Contain("false");
        audit.NewValue.Should().Contain("Khach da den lay xe");

        var history = await context.BookingStatusHistory.AsNoTracking().SingleAsync();
        history.ToStatus.Should().Be("InProgress");
        history.Note.Should().Contain("Nhân viên xác nhận");
    }

    [Fact]
    public async Task StaffConfirmCheckIn_WithActiveContract_SucceedsWithoutOverrideNote()
    {
        var (service, context, _) = CreateService("DepositPaid", hasInspectionReport: true, hasActiveContract: true);

        var response = await service.StaffConfirmCheckInAsync(BookingId, StaffId, "checked in normally");

        response.Status.Should().Be("InProgress");

        var audit = await context.AuditLogs.AsNoTracking().SingleAsync(log => log.Action == "CheckInOverrideWithoutActiveContract");
        audit.OldValue.Should().Contain("true");

        var history = await context.BookingStatusHistory.AsNoTracking().SingleAsync();
        history.Note.Should().Contain("Khách hàng xác nhận");
    }

    [Fact]
    public async Task CreateCheckInReport_BeforePickupDate_Throws()
    {
        var (service, _, _) = CreateService("DepositPaid", hasInspectionReport: false, hasActiveContract: true, startDateOffsetDays: 2);

        var act = async () => await service.CreateCheckInReportAsync(BookingId, OwnerId, new CreateInspectionReportRequest());

        (await act.Should().ThrowAsync<ValidationException>()).Which
            .Errors.Should().Contain(e => e.Contains("2 giờ"));
    }

    [Fact]
    public async Task StaffConfirmCheckIn_BeforePickupDate_Throws()
    {
        var (service, context, _) = CreateService("DepositPaid", hasInspectionReport: true, hasActiveContract: true, startDateOffsetDays: 2);

        var act = async () => await service.StaffConfirmCheckInAsync(BookingId, StaffId, "Ly do");

        (await act.Should().ThrowAsync<ValidationException>()).Which
            .Errors.Should().Contain(e => e.Contains("2 giờ"));

        // A later SaveChanges must not persist a success log for a rejected action.
        await context.SaveChangesAsync();
        (await context.AuditLogs.CountAsync()).Should().Be(0);
    }

    [Fact]
    public async Task ConfirmCheckIn_BeforePickupDate_Throws()
    {
        var (service, _, _) = CreateService("DepositPaid", hasInspectionReport: true, hasActiveContract: true, startDateOffsetDays: 2);

        var act = async () => await service.ConfirmCheckInAsync(BookingId, CustomerId);

        (await act.Should().ThrowAsync<ValidationException>()).Which
            .Errors.Should().Contain(e => e.Contains("2 giờ"));
    }

    [Fact]
    public async Task CreateCheckOutReport_BeforePickupDate_Throws()
    {
        var (service, _, _) = CreateService("InProgress", hasInspectionReport: true, hasActiveContract: true, startDateOffsetDays: 3);

        var act = async () => await service.CreateCheckOutReportAsync(BookingId, OwnerId, new CreateInspectionReportRequest());

        (await act.Should().ThrowAsync<ValidationException>()).Which
            .Errors.Should().Contain(e => e.Contains("ngày nhận xe"));
    }

    [Fact]
    public async Task CustomerReportReturn_BeforePickupDate_Throws()
    {
        var (service, _, _) = CreateService("InProgress", hasInspectionReport: true, hasActiveContract: true, startDateOffsetDays: 3);

        var act = async () => await service.CustomerReportReturnAsync(BookingId, CustomerId);

        (await act.Should().ThrowAsync<ValidationException>()).Which
            .Errors.Should().Contain(e => e.Contains("ngày nhận xe"));
    }

    [Fact]
    public async Task ConfirmCheckOut_BeforePickupDate_Throws()
    {
        var (service, _, _) = CreateService("Returning", hasInspectionReport: true, hasActiveContract: true, startDateOffsetDays: 3, seedCheckOut: true);

        var act = async () => await service.ConfirmCheckOutAsync(BookingId, CustomerId);

        (await act.Should().ThrowAsync<ValidationException>()).Which
            .Errors.Should().Contain(e => e.Contains("ngày nhận xe"));
    }

    [Fact]
    public async Task OwnerComplete_BeforePickupDate_Throws()
    {
        var (service, _, _) = CreateService("Completed", hasInspectionReport: true, hasActiveContract: true, startDateOffsetDays: 3, seedCheckOut: true);

        var act = async () => await service.OwnerCompleteAsync(BookingId, OwnerId);

        (await act.Should().ThrowAsync<ValidationException>()).Which
            .Errors.Should().Contain(e => e.Contains("ngày nhận xe"));
    }

    [Fact]
    public async Task ConfirmCheckOut_SetsReturned_WaitingOwnerReceipt()
    {
        var (service, _, _) = CreateService("Returning", hasInspectionReport: true, hasActiveContract: true, seedCheckOut: true);

        var response = await service.ConfirmCheckOutAsync(BookingId, CustomerId);

        response.Status.Should().Be("Returned");
    }

    [Fact]
    public async Task OwnerConfirmReceipt_Succeeds_FromReturned()
    {
        var (service, _, _) = CreateService("Returned", hasInspectionReport: true, hasActiveContract: true, seedCheckOut: true);

        var response = await service.OwnerConfirmReceiptAsync(BookingId, OwnerId);

        response.Status.Should().Be("Completed");
    }

    [Fact]
    public async Task OwnerConfirmReceipt_RequiresReturned()
    {
        var (service, _, _) = CreateService("InProgress", hasInspectionReport: true, hasActiveContract: true, seedCheckOut: true);

        var act = async () => await service.OwnerConfirmReceiptAsync(BookingId, OwnerId);

        (await act.Should().ThrowAsync<ValidationException>()).Which
            .Errors.Should().Contain(e => e.Contains("khách đã trả xe"));
    }

    [Fact]
    public async Task OwnerComplete_RequiresCompleted()
    {
        var (service, _, _) = CreateService("InProgress", hasInspectionReport: true, hasActiveContract: true, seedCheckOut: true);

        var act = async () => await service.OwnerCompleteAsync(BookingId, OwnerId);

        (await act.Should().ThrowAsync<ValidationException>()).Which
            .Errors.Should().Contain(e => e.Contains("cả hai bên"));
    }
}
