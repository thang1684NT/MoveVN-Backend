using FluentAssertions;
using System.Text.Json;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Logging.Abstractions;
using MoveVN.Application.Common.Exceptions;
using MoveVN.Application.Common.Interfaces;
using MoveVN.Application.Modules.Bookings.DTOs;
using MoveVN.Application.Modules.Bookings.Interfaces;
using MoveVN.Application.Modules.Bookings.Services;
using MoveVN.Application.Modules.Contracts.DTOs;
using MoveVN.Application.Modules.Contracts.Interfaces;
using MoveVN.Domain.Entities;
using MoveVN.Infrastructure.Persistence;
using MoveVN.Infrastructure.Persistence.Repositories;
using MoveVN.Infrastructure.Persistence.Repositories.Bookings;
using MoveVN.Infrastructure.Persistence.Repositories.Disputes;
using Xunit;

namespace MoveVN.Tests;

public class BookingServiceStaffCheckInTests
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

    private sealed class FakeRedisLockService : IRedisLockService
    {
        public Task<RedisLock?> AcquireLockAsync(string lockKey, TimeSpan expiry, CancellationToken cancellationToken = default)
            => Task.FromResult<RedisLock?>(new RedisLock(lockKey, Guid.NewGuid().ToString(), DateTime.UtcNow));
        public Task ReleaseLockAsync(RedisLock lockObj, CancellationToken cancellationToken = default) => Task.CompletedTask;
    }

    private sealed class FakeCloudinaryService : ICloudinaryService
    {
        public bool FailUploads { get; init; }

        public Task<CloudinaryUploadResult> UploadAsync(Stream fileStream, string fileName, string folder, CancellationToken cancellationToken = default)
            => FailUploads
                ? throw new InvalidOperationException("Image upload failed")
                : Task.FromResult(new CloudinaryUploadResult(fileName, $"https://images.example.com/{folder}/{fileName}", 100, 100, 100));
        public Task<CloudinaryUploadResult> UploadWithPublicIdAsync(Stream fileStream, string fileName, string publicId, CancellationToken cancellationToken = default)
            => throw new NotSupportedException();
        public Task<string> GetSignedUrlAsync(string publicId, int expiryMinutes = 60)
            => throw new NotSupportedException();
        public Task DeleteAsync(string publicId, CancellationToken cancellationToken = default)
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
            => throw new NotSupportedException();
        public Task CancelContractAsync(long contractId, long cancelledBy, string reason, CancellationToken cancellationToken = default)
            => throw new NotSupportedException();
    }

    private static (BookingService Service, AppDbContext Context, FakeContractService Contract) CreateService(
        string bookingStatus,
        bool hasInspectionReport,
        bool hasActiveContract,
        int startDateOffsetDays = -1,
        bool seedCheckOut = false,
        ICloudinaryService? cloudinary = null)
    {
        var options = new DbContextOptionsBuilder<AppDbContext>()
            .UseInMemoryDatabase(Guid.NewGuid().ToString())
            .Options;
        var context = new AppDbContext(options);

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
            null!,
            new FakeRedisLockService(),
            null!,
            null!,
            new DisputeRepository(context),
            cloudinary ?? new FakeCloudinaryService(),
            null!,
            null!,
            null!,
            NullLogger<BookingService>.Instance,
            null!,
            contractService,
            new AuditLogRepository(context));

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

        var audit = await context.AuditLogs.AsNoTracking().SingleAsync(log => log.Action == "CheckInOverrideWithoutActiveContract");
        audit.ActorId.Should().Be(StaffId);
        audit.Action.Should().Be("CheckInOverrideWithoutActiveContract");
        audit.EntityId.Should().Be(BookingId);
        audit.OldValue.Should().Contain("false");
        audit.NewValue.Should().Contain("Khach da den lay xe");

        var confirmation = await context.AuditLogs.AsNoTracking().SingleAsync(log => log.Action == "ConfirmCheckIn");
        confirmation.ActorId.Should().Be(StaffId);
        confirmation.ActorRole.Should().Be("Staff/Admin");
        using var confirmationPayload = JsonDocument.Parse(confirmation.NewValue!);
        confirmationPayload.RootElement.GetProperty("overrideReason").GetString().Should().Be("Khach da den lay xe nhung chua ky hop dong");
        context.AuditLogs.Should().HaveCount(2);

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
    public async Task CustomerComplete_BeforePickupDate_Throws()
    {
        var (service, _, _) = CreateService("InProgress", hasInspectionReport: true, hasActiveContract: true, startDateOffsetDays: 3, seedCheckOut: true);

        var act = async () => await service.CompleteAsync(BookingId, CustomerId);

        (await act.Should().ThrowAsync<ValidationException>()).Which
            .Errors.Should().Contain(e => e.Contains("ngày nhận xe"));
    }

    [Fact]
    public async Task ConfirmCheckOut_BeforePickupDate_Throws()
    {
        var (service, _, _) = CreateService("InProgress", hasInspectionReport: true, hasActiveContract: true, startDateOffsetDays: 3, seedCheckOut: true);

        var act = async () => await service.ConfirmCheckOutAsync(BookingId, CustomerId);

        (await act.Should().ThrowAsync<ValidationException>()).Which
            .Errors.Should().Contain(e => e.Contains("ngày nhận xe"));
    }

    [Fact]
    public async Task OwnerComplete_BeforePickupDate_Throws()
    {
        var (service, _, _) = CreateService("InProgress", hasInspectionReport: true, hasActiveContract: true, startDateOffsetDays: 3, seedCheckOut: true);

        var act = async () => await service.OwnerCompleteAsync(BookingId, OwnerId);

        (await act.Should().ThrowAsync<ValidationException>()).Which
            .Errors.Should().Contain(e => e.Contains("ngày nhận xe"));
    }

    [Theory]
    [InlineData(false, "CreateCheckInReport", "DepositPaid", "CheckIn")]
    [InlineData(true, "CreateCheckOutReport", "InProgress", "CheckOut")]
    public async Task CreateInspectionReport_RecordsOwnerEvidenceAudit(
        bool checkOut, string action, string status, string reportType)
    {
        var (service, context, _) = CreateService(status, hasInspectionReport: false, hasActiveContract: true);
        using var firstImage = new MemoryStream([1, 2, 3]);
        using var secondImage = new MemoryStream([4, 5, 6]);
        var request = new CreateInspectionReportRequest
        {
            OdometerKm = 12500,
            FuelLevel = "75%",
            DamageNoted = true,
            DamageDescription = "Trầy cửa trái",
            Images = [
                new InspectionImageUpload { Content = firstImage, FileName = "front.jpg" },
                new InspectionImageUpload { Content = secondImage, FileName = "left.jpg" },
            ],
        };

        var report = checkOut
            ? await service.CreateCheckOutReportAsync(BookingId, OwnerId, request)
            : await service.CreateCheckInReportAsync(BookingId, OwnerId, request);

        var audit = await context.AuditLogs.AsNoTracking().SingleAsync();
        audit.Action.Should().Be(action);
        audit.ActorId.Should().Be(OwnerId);
        audit.ActorRole.Should().Be("Owner");
        audit.EntityType.Should().Be(nameof(Booking));
        audit.EntityId.Should().Be(BookingId);
        audit.CreatedAt.Should().BeCloseTo(DateTime.UtcNow, TimeSpan.FromSeconds(5));
        using var old = JsonDocument.Parse(audit.OldValue!);
        old.RootElement.GetProperty("status").GetString().Should().Be(status);
        old.RootElement.GetProperty("inspectionReportId").ValueKind.Should().Be(JsonValueKind.Null);
        using var payload = JsonDocument.Parse(audit.NewValue!);
        var snapshot = payload.RootElement;
        snapshot.GetProperty("inspectionReportId").GetInt64().Should().Be(report.Id);
        snapshot.GetProperty("inspectionType").GetString().Should().Be(reportType);
        snapshot.GetProperty("odometerKm").GetInt32().Should().Be(12500);
        snapshot.GetProperty("fuelLevel").GetString().Should().Be("75%");
        snapshot.GetProperty("damageNoted").GetBoolean().Should().BeTrue();
        snapshot.GetProperty("damageDescription").GetString().Should().Be("Trầy cửa trái");
        snapshot.GetProperty("isCustomerConfirmed").GetBoolean().Should().BeFalse();
        snapshot.GetProperty("imageUrls").EnumerateArray().Select(value => value.GetString())
            .Should().BeEquivalentTo(report.Images.Select(image => image.ImageUrl));
        (await context.BookingStatusHistory.CountAsync()).Should().Be(1);
    }

    [Theory]
    [InlineData(false, "ConfirmCheckIn", "DepositPaid", "InProgress")]
    [InlineData(true, "ConfirmCheckOut", "InProgress", "Completed")]
    public async Task ConfirmInspection_RecordsCustomerAndStatusTransition(
        bool checkOut, string action, string oldStatus, string newStatus)
    {
        var (service, context, _) = CreateService(oldStatus, hasInspectionReport: true, hasActiveContract: true, seedCheckOut: checkOut);
        var result = checkOut
            ? await service.ConfirmCheckOutAsync(BookingId, CustomerId)
            : await service.ConfirmCheckInAsync(BookingId, CustomerId);

        result.Status.Should().Be(newStatus);
        var audit = await context.AuditLogs.AsNoTracking().SingleAsync();
        audit.Action.Should().Be(action);
        audit.ActorId.Should().Be(CustomerId);
        audit.ActorRole.Should().Be("Customer");
        audit.EntityId.Should().Be(BookingId);
        using var old = JsonDocument.Parse(audit.OldValue!);
        old.RootElement.GetProperty("status").GetString().Should().Be(oldStatus);
        old.RootElement.GetProperty("isCustomerConfirmed").GetBoolean().Should().BeFalse();
        using var snapshot = JsonDocument.Parse(audit.NewValue!);
        snapshot.RootElement.GetProperty("status").GetString().Should().Be(newStatus);
        snapshot.RootElement.GetProperty("isCustomerConfirmed").GetBoolean().Should().BeTrue();
        snapshot.RootElement.GetProperty("inspectionReportId").GetInt64().Should().BeGreaterThan(0);
        if (!checkOut) snapshot.RootElement.GetProperty("hasActiveContract").GetBoolean().Should().BeTrue();

        // Retrying the same confirmation must not add another success event.
        Func<Task> retry = async () => {
            if (checkOut) await service.ConfirmCheckOutAsync(BookingId, CustomerId);
            else await service.ConfirmCheckInAsync(BookingId, CustomerId);
        };
        await retry.Should().ThrowAsync<ValidationException>();
        (await context.AuditLogs.CountAsync()).Should().Be(1);
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task CreateInspection_UploadFailureDoesNotWriteSuccessAudit(bool checkOut)
    {
        var (service, context, _) = CreateService(checkOut ? "InProgress" : "DepositPaid", false, true,
            cloudinary: new FakeCloudinaryService { FailUploads = true });
        using var image = new MemoryStream([1, 2, 3]);
        var request = new CreateInspectionReportRequest { Images = [new InspectionImageUpload { Content = image, FileName = "front.jpg" }] };
        Func<Task> act = async () => {
            if (checkOut) await service.CreateCheckOutReportAsync(BookingId, OwnerId, request);
            else await service.CreateCheckInReportAsync(BookingId, OwnerId, request);
        };
        await act.Should().ThrowAsync<InvalidOperationException>();
        await context.SaveChangesAsync();
        (await context.AuditLogs.CountAsync()).Should().Be(0);
        (await context.InspectionReports.CountAsync()).Should().Be(0);
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task ConfirmInspection_WrongCustomerDoesNotWriteSuccessAudit(bool checkOut)
    {
        var (service, context, _) = CreateService(checkOut ? "InProgress" : "DepositPaid", true, true, seedCheckOut: checkOut);
        Func<Task> act = async () => {
            if (checkOut) await service.ConfirmCheckOutAsync(BookingId, OwnerId);
            else await service.ConfirmCheckInAsync(BookingId, OwnerId);
        };
        await act.Should().ThrowAsync<ValidationException>();
        await context.SaveChangesAsync();
        (await context.AuditLogs.CountAsync()).Should().Be(0);
    }

    [Theory]
    [InlineData("Create", 1)]
    [InlineData("Create", 2)]
    [InlineData("Customer", 1)]
    [InlineData("Customer", 2)]
    [InlineData("Staff", 1)]
    [InlineData("Staff", 2)]
    public async Task EarlyCheckIn_WithinTwoHoursAndFreeVehicle_Succeeds(string operation, int hours)
    {
        var (service, context, _) = CreateService("DepositPaid", operation != "Create", true);
        var booking = await context.Bookings.SingleAsync();
        var scheduledStart = DateTime.UtcNow.AddHours(hours);
        booking.StartDate = scheduledStart;
        await context.SaveChangesAsync();
        using var image = new MemoryStream([1, 2, 3]);

        if (operation == "Create")
            await service.CreateCheckInReportAsync(BookingId, OwnerId, new CreateInspectionReportRequest
            { Images = [new InspectionImageUpload { Content = image, FileName = "front.jpg" }] });
        else if (operation == "Customer") await service.ConfirmCheckInAsync(BookingId, CustomerId);
        else await service.StaffConfirmCheckInAsync(BookingId, StaffId, "Early pickup");

        booking.StartDate.Should().Be(scheduledStart);
        booking.Status.Should().Be(operation == "Create" ? "DepositPaid" : "InProgress");
        var audit = await context.AuditLogs.SingleAsync(log => log.Action == (operation == "Create" ? "CreateCheckInReport" : "ConfirmCheckIn"));
        using var payload = JsonDocument.Parse(audit.NewValue!);
        payload.RootElement.GetProperty("performedBeforeScheduledPickup").GetBoolean().Should().BeTrue();
        payload.RootElement.GetProperty("scheduledStartDate").GetDateTime().Should().Be(scheduledStart);
    }

    [Theory]
    [InlineData("Create")]
    [InlineData("Customer")]
    [InlineData("Staff")]
    public async Task EarlyCheckIn_MoreThanTwoHours_IsRejected(string operation)
    {
        var (service, context, _) = CreateService("DepositPaid", operation != "Create", true);
        (await context.Bookings.SingleAsync()).StartDate = DateTime.UtcNow.AddHours(2).AddMinutes(1);
        await context.SaveChangesAsync();
        Func<Task> act = async () => {
            if (operation == "Create") await service.CreateCheckInReportAsync(BookingId, OwnerId, new CreateInspectionReportRequest());
            else if (operation == "Customer") await service.ConfirmCheckInAsync(BookingId, CustomerId);
            else await service.StaffConfirmCheckInAsync(BookingId, StaffId, "Early pickup");
        };
        (await act.Should().ThrowAsync<ValidationException>()).Which.Errors.Should().Contain(e => e.Contains("2 giờ"));
        await context.SaveChangesAsync();
        (await context.AuditLogs.CountAsync()).Should().Be(0);
    }

    [Theory]
    [InlineData("Pending", false)]
    [InlineData("Approved", false)]
    [InlineData("DepositPaid", false)]
    [InlineData("Confirmed", false)]
    [InlineData("InProgress", true)]
    public async Task EarlyCheckIn_BusyVehicleOrOverdueRental_IsRejected(string otherStatus, bool overdue)
    {
        var (service, context, _) = CreateService("DepositPaid", true, true);
        var booking = await context.Bookings.SingleAsync();
        booking.StartDate = DateTime.UtcNow.AddHours(1);
        context.Bookings.Add(new Booking { Id = 99, VehicleId = booking.VehicleId, Status = otherStatus,
            StartDate = DateTime.UtcNow.AddHours(-2), EndDate = DateTime.UtcNow.AddMinutes(overdue ? -10 : 30) });
        await context.SaveChangesAsync();
        Func<Task> customer = async () => await service.ConfirmCheckInAsync(BookingId, CustomerId);
        Func<Task> staff = async () => await service.StaffConfirmCheckInAsync(BookingId, StaffId, "Early pickup");
        Func<Task> owner = async () => await service.CreateCheckInReportAsync(BookingId, OwnerId, new CreateInspectionReportRequest());
        foreach (var act in new[] { customer, staff, owner })
            (await act.Should().ThrowAsync<ValidationException>()).Which.Errors.Should().Contain(e => e.Contains("Xe chưa trống"));
        await context.SaveChangesAsync();
        (await context.AuditLogs.CountAsync()).Should().Be(0);
    }

    [Fact]
    public async Task EarlyCheckIn_OwnerBlockedDate_IsRejectedAndExposedInBookingResponse()
    {
        var (service, context, _) = CreateService("DepositPaid", true, true);
        var booking = await context.Bookings.SingleAsync();
        booking.StartDate = DateTime.UtcNow.AddHours(1);
        var today = DateOnly.FromDateTime(DateTime.UtcNow.AddHours(7));
        context.BlockedDates.Add(new BlockedDate { VehicleId = booking.VehicleId, StartDate = today, EndDate = today.AddDays(1) });
        await context.SaveChangesAsync();
        var response = await service.GetByIdAsync(BookingId, OwnerId, false);
        response.CanCheckInNow.Should().BeFalse();
        response.CheckInOpensAt.Should().Be(booking.StartDate.AddHours(-2));
        response.CheckInUnavailableReason.Should().Contain("Xe chưa trống");
        Func<Task> act = async () => await service.ConfirmCheckInAsync(BookingId, CustomerId);
        await act.Should().ThrowAsync<ValidationException>();
        (await context.AuditLogs.CountAsync()).Should().Be(0);
    }
}
