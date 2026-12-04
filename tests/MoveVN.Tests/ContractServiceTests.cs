using System.Text.Json;
using FluentAssertions;
using Microsoft.EntityFrameworkCore;
using MoveVN.Application.Common.Exceptions;
using MoveVN.Application.Common.Errors;
using MoveVN.Application.Common.Interfaces;
using MoveVN.Application.Common.Models;
using MoveVN.Application.Interfaces;
using MoveVN.Application.Modules.AuditLogs.Interfaces;
using MoveVN.Domain.Documents;
using MoveVN.Application.Modules.Auth.Interfaces;
using MoveVN.Application.Modules.Contracts.DTOs;
using MoveVN.Application.Modules.Contracts.Interfaces;
using MoveVN.Application.Modules.Contracts.Services;
using MoveVN.Application.Modules.Notifications.DTOs;
using MoveVN.Application.Modules.Notifications.Interfaces;
using MoveVN.Application.Modules.Payments.Interfaces;
using MoveVN.Application.Modules.SystemConfigs.DTOs;
using MoveVN.Application.Modules.SystemConfigs.Interfaces;
using MoveVN.Application.Modules.UserSecurity.DTOs;
using MoveVN.Application.Modules.UserSecurity.Interfaces;
using MoveVN.Domain.Entities;
using MoveVN.Domain.Enums;
using MoveVN.Infrastructure.Persistence;
using MoveVN.Infrastructure.Persistence.Repositories;
using MoveVN.Infrastructure.Persistence.Repositories.Bookings;
using MoveVN.Infrastructure.Persistence.Repositories.Contracts;
using Xunit;

namespace MoveVN.Tests;

public partial class ContractServiceTests
{
    private const long OwnerId = 101;
    private const long CustomerId = 202;
    private const long BookingId = 41;

    private static readonly JsonSerializerOptions SnapshotJsonOptions = new(JsonSerializerDefaults.Web);

    private sealed class FakeOtpService : IOtpService
    {
        public List<long?> EntityIds { get; } = [];
        public string VerifyLabel { get; set; } = "123456";

        public Task CreateOtpAsync(string email, OtpPurpose purpose, long? userId, string? ipAddress, CancellationToken cancellationToken = default, long? entityId = null)
        {
            EntityIds.Add(entityId);
            return Task.CompletedTask;
        }

        public Task VerifyOtpAsync(string email, string otp, OtpPurpose purpose, CancellationToken cancellationToken = default, long? entityId = null)
        {
            if (otp != VerifyLabel)
                throw new ValidationException(["Mã OTP không hợp lệ."]);
            return Task.CompletedTask;
        }

        public Task<int> GetResendCountAsync(string email, CancellationToken cancellationToken = default) => Task.FromResult(0);
    }

    private sealed class FakeEmailSender : IEmailSender
    {
        public int NotificationCount { get; private set; }
        public List<(string Email, string Title)> Notifications { get; } = [];

        public Task SendOtpAsync(string email, string otp, string purpose, CancellationToken cancellationToken = default) => Task.CompletedTask;
        public Task SendDepositRequestAsync(string email, string customerName, string bookingCode, string vehicleName, decimal depositAmount, CancellationToken cancellationToken = default) => Task.CompletedTask;
        public Task SendNotificationAsync(string email, string recipientName, string title, string body, CancellationToken cancellationToken = default, string? emailType = null)
        {
            NotificationCount++;
            Notifications.Add((email, title));
            return Task.CompletedTask;
        }

        public Task SendBroadcastAsync(string email, string recipientName, string title, string body, long emailAccountId, CancellationToken cancellationToken = default)
            => SendNotificationAsync(email, recipientName, title, body, cancellationToken);
    }

    private sealed class FakePdfGenerator : IContractPdfGenerator
    {
        public byte[] GeneratePdf(ContractContentDto content) => [0x25, 0x50, 0x44, 0x46, 0x2D, 0x31, 0x2E, 0x34];
    }

    private sealed class FakeNotificationService : INotificationService
    {
        public List<CreateNotificationRequest> Created { get; } = [];

        public Task<PagedResult<NotificationResponse>> GetMineAsync(bool? unreadOnly, int page, int pageSize, CancellationToken cancellationToken = default, string? lang = null, string? category = null)
            => Task.FromResult(new PagedResult<NotificationResponse>());
        public Task<NotificationUnreadCountResponse> GetUnreadCountAsync(CancellationToken cancellationToken = default)
            => Task.FromResult(new NotificationUnreadCountResponse());
        public Task<NotificationResponse> MarkAsReadAsync(long id, CancellationToken cancellationToken = default, string? lang = null)
            => throw new NotSupportedException();
        public Task<MarkAllNotificationsReadResponse> MarkAllAsReadAsync(CancellationToken cancellationToken = default)
            => Task.FromResult(new MarkAllNotificationsReadResponse());
        public Task<NotificationResponse> CreateAsync(CreateNotificationRequest request, CancellationToken cancellationToken = default)
        {
            Created.Add(request);
            return Task.FromResult(new NotificationResponse());
        }
        public Task<BroadcastNotificationResponse> BroadcastAsync(BroadcastNotificationRequest request, CancellationToken cancellationToken = default)
            => Task.FromResult(new BroadcastNotificationResponse());
    }

    private sealed class FakeSystemConfigService : ISystemConfigService
    {
        public int ExtTopupHours { get; set; } = 24;

        public Task<IReadOnlyList<SystemConfigResponse>> GetAllAsync(CancellationToken cancellationToken = default)
            => Task.FromResult<IReadOnlyList<SystemConfigResponse>>([]);
        public Task<IReadOnlyList<SystemConfigResponse>> UpdateAsync(UpdateSystemConfigRequest request, long? updatedBy, CancellationToken cancellationToken = default)
            => Task.FromResult<IReadOnlyList<SystemConfigResponse>>([]);
        public Task<string> GetStringAsync(string key, string fallback, CancellationToken cancellationToken = default)
            => Task.FromResult(fallback);
        public Task<int> GetIntAsync(string key, int fallback, CancellationToken cancellationToken = default)
            => Task.FromResult(key == SystemConfigKeys.ExtTopupPayWindowHours ? ExtTopupHours : fallback);
        public Task<decimal> GetDecimalAsync(string key, decimal fallback, CancellationToken cancellationToken = default)
            => Task.FromResult(fallback);
        public Task<bool> GetBoolAsync(string key, bool fallback, CancellationToken cancellationToken = default)
            => Task.FromResult(fallback);
    }

    private sealed class FakeRedisLockService : IRedisLockService
    {
        public Task<RedisLock?> AcquireLockAsync(string lockKey, TimeSpan expiry, CancellationToken cancellationToken = default)
            => Task.FromResult<RedisLock?>(new RedisLock(lockKey, Guid.NewGuid().ToString("N"), DateTime.UtcNow));
        public Task ReleaseLockAsync(RedisLock lockObj, CancellationToken cancellationToken = default)
            => Task.CompletedTask;
    }

    private sealed class FakeContractViewGrantService : IContractViewGrantService
    {
        private readonly HashSet<(long UserId, long ContractId)> _grants = [];

        public Task GrantAsync(long userId, long contractId, CancellationToken cancellationToken = default)
        {
            _grants.Add((userId, contractId));
            return Task.CompletedTask;
        }

        public Task<bool> HasAsync(long userId, long contractId, CancellationToken cancellationToken = default)
            => Task.FromResult(_grants.Contains((userId, contractId)));
    }

    private sealed class FakeEncryptionService : IEncryptionService
    {
        public string? Encrypt(string? plainText) => plainText;
        public string? Decrypt(string? cipherTextBase64) => cipherTextBase64;
    }

    private sealed class FakeAuditLogService : IAuditLogService
    {
        public Task LogAsync(long? actorId, string actorRole, string action, string entityType, long? entityId, object? oldValue = null, object? newValue = null, string? ipAddress = null, CancellationToken ct = default)
            => Task.CompletedTask;
        public Task<(List<AuditLogDocument> Items, int TotalCount)> GetPagedAsync(string? entityType, string? action, DateTime? from, DateTime? to, int page, int pageSize, CancellationToken ct = default)
            => Task.FromResult((new List<AuditLogDocument>(), 0));
    }

    private sealed class FakeContractAuditLogService : IContractAuditLogService
    {        public List<(long ContractId, long? ActorId, string ActorRole, string Action, string? Note)> Entries { get; } = [];
        public Task LogAsync(long contractId, long? actorId, string actorName, string actorRole, string action, string? oldStatus, string? newStatus, string? note = null, CancellationToken ct = default)
        {
            Entries.Add((contractId, actorId, actorRole, action, note));
            return Task.CompletedTask;
        }
        public Task<List<ContractAuditLogItem>> GetByContractIdAsync(long contractId, int limit = 100, CancellationToken ct = default)
            => Task.FromResult(new List<ContractAuditLogItem>());
    }

    private sealed class FakePinService : IPinService
    {
        public string ValidPin { get; set; } = "654321";

        public Task<PinStatusResponse> GetStatusAsync(CancellationToken cancellationToken = default)
            => throw new NotSupportedException();
        public Task RequestSetupPinOtpAsync(CancellationToken cancellationToken = default)
            => throw new NotSupportedException();
        public Task SetupPinAsync(SetupPinRequest request, CancellationToken cancellationToken = default)
            => throw new NotSupportedException();
        public Task ChangePinAsync(ChangePinRequest request, CancellationToken cancellationToken = default)
            => throw new NotSupportedException();
        public Task VerifyPinAsync(long userId, string pinCode, CancellationToken cancellationToken = default)
        {
            if (pinCode != ValidPin)
                throw new ValidationException(["Mã PIN không chính xác."]);
            return Task.CompletedTask;
        }
        public Task VerifyCurrentUserPinAsync(string pinCode, CancellationToken cancellationToken = default)
            => VerifyPinAsync(0, pinCode, cancellationToken);
        public Task<ViewDocumentPlaintextResponse> VerifyPinAndViewDocumentAsync(VerifyPinViewDocumentRequest request, CancellationToken cancellationToken = default)
            => throw new NotSupportedException();
        public Task RequestForgotPinOtpAsync(ForgotPinRequestOtpRequest request, CancellationToken cancellationToken = default)
            => throw new NotSupportedException();
        public Task ResetPinAsync(ForgotPinResetRequest request, CancellationToken cancellationToken = default)
            => throw new NotSupportedException();
    }

    private static (AppDbContext Context, ContractService Service, FakeOtpService Otp, FakeEmailSender Email, FakeNotificationService Notifications, FakeContractAuditLogService Audit) CreateService(string bookingStatus = "Approved", IPayOsService? payOsService = null, IEncryptionService? encryption = null)
    {
        var options = new DbContextOptionsBuilder<AppDbContext>()
            .UseInMemoryDatabase(Guid.NewGuid().ToString())
            .Options;
        var context = new AppDbContext(options);
        SeedCoreData(context, bookingStatus);
        context.SaveChanges();

        var otp = new FakeOtpService();
        var email = new FakeEmailSender();
        var notifications = new FakeNotificationService();
        var audit = new FakeContractAuditLogService();
        var config = new FakeSystemConfigService();
        var service = new ContractService(
            new ContractRepository(context),
            new BookingRepository(context),
            new WalletRepository(context),
            new PaymentRepository(context),
            new UnitOfWork(context),
            config,
            new FakeRedisLockService(),
            otp,
            email,
            new FakePdfGenerator(),
            notifications,
            new FakeContractViewGrantService(),
            new FakePinService(),
            encryption ?? new FakeEncryptionService(),
            audit,
            new FakeAuditLogService(),
            payOsService);

        return (context, service, otp, email, notifications, audit);
    }

    private static void SeedCoreData(AppDbContext context, string bookingStatus = "Approved")
    {
        var brand = new VehicleBrand { Id = 1, Name = "VinFast", VehicleType = "SUV", IsActive = true };
        var model = new VehicleModel { Id = 1, BrandId = 1, Name = "VF 8", IsActive = true };
        var variant = new VehicleModelVariant { Id = 1, ModelId = 1, Name = "Eco", VehicleType = "SUV", IsActive = true };

        var owner = new User { Id = OwnerId, Email = "owner@example.com", FullName = "Chu xe A", Phone = "0901111222", Status = "Active" };
        var customer = new User { Id = CustomerId, Email = "customer@example.com", FullName = "Khach B", Phone = "0903333444", Status = "Active" };

        var vehicle = new Vehicle
        {
            Id = 31,
            OwnerId = OwnerId,
            BrandId = 1,
            ModelId = 1,
            VariantId = 1,
            VehicleType = "SUV",
            Year = 2024,
            LicensePlate = "30A-12345",
            Address = "Ha Noi",
            PricePerDay = 500_000,
            Status = VehicleStatus.Approved,
            Brand = brand,
            Model = model,
            Variant = variant,
        };

        var booking = new Booking
        {
            Id = BookingId,
            BookingCode = "BK0001",
            CustomerId = CustomerId,
            VehicleId = 31,
            OwnerId = OwnerId,
            StartDate = new DateTime(2026, 10, 1, 9, 0, 0),
            EndDate = new DateTime(2026, 10, 3, 18, 0, 0),
            TotalDays = 3,
            BasePrice = 1_500_000m,
            PlatformFee = 75_000m,
            DepositAmount = 300_000m,
            TotalAmount = 1_575_000m,
            PickupAddress = "Ha Noi",
            ReturnAddress = "Ha Noi",
            Status = bookingStatus,
        };

        context.VehicleBrand.Add(brand);
        context.VehicleModel.Add(model);
        context.VehicleModelVariant.Add(variant);
        context.Users.AddRange(owner, customer);
        context.Vehicles.Add(vehicle);
        context.Bookings.Add(booking);
        context.CustomerProfiles.AddRange(
            new CustomerProfile { Id = 1, UserId = OwnerId, NationalIdMasked = "001xxxxxxxx", Address = "Ha Noi" },
            new CustomerProfile { Id = 2, UserId = CustomerId, NationalIdMasked = "002xxxxxxxx", Address = "Ha Noi" });

        var days = new[] { new DateOnly(2026, 10, 1), new DateOnly(2026, 10, 2), new DateOnly(2026, 10, 3) };
        for (var i = 0; i < days.Length; i++)
        {
            context.BookingPricingDetails.Add(new BookingPricingDetail
            {
                Id = i + 1,
                BookingId = BookingId,
                RentalDate = days[i],
                BasePrice = 500_000m,
                DemandRate = 1m,
                TotalAdjustment = 0m,
                FinalMultiplier = 1m,
                FinalDailyPrice = 500_000m,
            });
        }
    }

    private static async Task PreparePaidBookingForExtensionAsync(AppDbContext context)
    {
        var booking = await context.Bookings.SingleAsync(b => b.Id == BookingId);
        booking.Status = "DepositPaid";
        booking.EscrowStatus = "Held";
        if (booking.EscrowAmount == 0m) booking.EscrowAmount = 300_000m;
        await context.SaveChangesAsync();
    }

    private static ContractSnapshot? Snapshot(Contract contract)
        => string.IsNullOrWhiteSpace(contract.DataSnapshotJson)
            ? null
            : JsonSerializer.Deserialize<ContractSnapshot>(contract.DataSnapshotJson, SnapshotJsonOptions);

    [Theory]
    [InlineData("InProgress")]
    [InlineData("Pending")]
    [InlineData("Cancelled")]
    [InlineData("Completed")]
    public async Task CreateContract_Rejects_WhenBookingNotInCreatableStatus(string status)
    {
        var (_, service, _, _, _, _) = CreateService(status);

        var act = async () => await service.CreateAsync(BookingId, OwnerId);

        (await act.Should().ThrowAsync<ValidationException>()).Which
            .Errors.Should().Contain(e => e.Contains("Approved"));
    }

    [Theory]
    [InlineData("Approved")]
    [InlineData("DepositPaid")]
    public async Task CreateContract_Succeeds_WhenBookingIsCreatable(string status)
    {
        var (context, service, _, _, _, _) = CreateService(status);

        var contract = await service.CreateAsync(BookingId, OwnerId);

        contract.Status.Should().Be(ContractStatus.PendingSigning);
        contract.SentAt.Should().NotBeNull();
        contract.ContractNumber.Should().Be("HD-BK0001");
        contract.Version.Should().Be("1.0");
        contract.OwnerId.Should().Be(OwnerId);
        contract.CustomerId.Should().Be(CustomerId);
        contract.VerificationCode.Should().MatchRegex("^[0-9]{6}$");
        contract.DataSnapshotJson.Should().NotBeNullOrWhiteSpace();

        var saved = await context.Contracts.AsNoTracking().SingleAsync();
        saved.Id.Should().Be(contract.Id);
    }

    [Fact]
    public async Task CreateContract_Blocks_WhenLiveContractExists()
    {
        var (context, service, _, email, _, _) = CreateService();
        await service.CreateAsync(BookingId, OwnerId);
        context.ChangeTracker.Clear();

        var act = async () => await service.CreateAsync(BookingId, OwnerId);

        (await act.Should().ThrowAsync<AppException>()).Which
            .ErrorCode.Should().Be(ErrorCode.CONTRACT_ALREADY_EXISTS);
        context.Contracts.Count().Should().Be(1);
    }

    [Fact]
    public async Task CreateContract_AfterTerminalState_UsesNextVersion_WithoutViolatingUniqueIndex()
    {
        var (context, service, _, _, _, _) = CreateService();
        var first = await service.CreateAsync(BookingId, OwnerId);
        first.Version.Should().Be("1.0");
        context.ChangeTracker.Clear();

        await service.CancelContractAsync(first.Id, OwnerId, "Sai thong tin");

        var recreated = await service.CreateAsync(BookingId, OwnerId);

        recreated.Id.Should().NotBe(first.Id);
        recreated.Version.Should().Be("2.0");
        recreated.Status.Should().Be(ContractStatus.PendingSigning);

        var all = await context.Contracts.AsNoTracking().OrderBy(c => c.Id).ToListAsync();
        all.Should().HaveCount(2);
        all.Select(c => c.Version).Should().OnlyHaveUniqueItems();
        all.Select(c => (c.ContractNumber, c.Version)).Should().OnlyHaveUniqueItems();

        context.ChangeTracker.Clear();
        recreated.Status = ContractStatus.Active;
        context.Contracts.Update(recreated);
        await context.SaveChangesAsync();
        context.ChangeTracker.Clear();
        await PreparePaidBookingForExtensionAsync(context);
        var extension = await service.CreateExtensionAsync(recreated.Id, 5, OwnerId);
        extension.Version.Should().Be("2.1");
    }

    [Fact]
    public async Task CreateContract_Throws_WhenBookingMissing()
    {
        var (_, service, _, _, _, _) = CreateService();

        var act = async () => await service.CreateAsync(999_999, OwnerId);

        await act.Should().ThrowAsync<NotFoundException>();
    }

    [Fact]
    public async Task SendViewOtp_ScopesOtpToContractId()
    {
        var (_, service, otp, _, _, _) = CreateService();
        var contract = await service.CreateAsync(BookingId, OwnerId);

        await service.SendViewOtpAsync(contract.Id, OwnerId, "1.2.3.4");

        otp.EntityIds.Should().BeEquivalentTo([contract.Id]);
    }

    [Fact]
    public async Task VerifyViewOtp_IssuesGrant_ForSubsequentViewWithoutOtp()
    {
        var (_, service, _, _, _, _) = CreateService();
        var contract = await service.CreateAsync(BookingId, OwnerId);

        var act = async () => await service.GetContentWithGrantAsync(contract.Id, OwnerId);
        await act.Should().ThrowAsync<AppException>();

        await service.VerifyViewOtpAsync(contract.Id, OwnerId, "123456");

        var content = await service.GetContentWithGrantAsync(contract.Id, OwnerId);
        content.ContractNumber.Should().NotBeNullOrWhiteSpace();
    }

    [Fact]
    public async Task VerifyViewOtp_GrantNotSharedWithOtherParty()
    {
        var (_, service, _, _, _, _) = CreateService();
        var contract = await service.CreateAsync(BookingId, OwnerId);

        await service.VerifyViewOtpAsync(contract.Id, OwnerId, "123456");

        var act = async () => await service.GetContentWithGrantAsync(contract.Id, CustomerId);
        await act.Should().ThrowAsync<AppException>();
    }

    [Fact]
    public async Task VerifyViewPin_IssuesGrant_ForSubsequentViewWithoutPin()
    {
        var (_, service, _, _, _, _) = CreateService();
        var contract = await service.CreateAsync(BookingId, OwnerId);

        var act = async () => await service.GetContentWithGrantAsync(contract.Id, OwnerId);
        await act.Should().ThrowAsync<AppException>();

        var content = await service.VerifyViewPinAsync(contract.Id, OwnerId, "654321");
        content.ContractNumber.Should().NotBeNullOrWhiteSpace();

        var granted = await service.GetContentWithGrantAsync(contract.Id, OwnerId);
        granted.ContractNumber.Should().Be(content.ContractNumber);
    }

    [Fact]
    public async Task VerifyViewPin_WrongPin_ThrowsAndIssuesNoGrant()
    {
        var (_, service, _, _, _, _) = CreateService();
        var contract = await service.CreateAsync(BookingId, OwnerId);

        var act = async () => await service.VerifyViewPinAsync(contract.Id, OwnerId, "000000");
        await act.Should().ThrowAsync<ValidationException>();

        var granted = async () => await service.GetContentWithGrantAsync(contract.Id, OwnerId);
        await granted.Should().ThrowAsync<AppException>();
    }

    [Fact]
    public async Task VerifyViewPin_NonParty_Throws()
    {
        var (_, service, _, _, _, _) = CreateService();
        var contract = await service.CreateAsync(BookingId, OwnerId);

        var act = async () => await service.VerifyViewPinAsync(contract.Id, 999999, "654321");
        await act.Should().ThrowAsync<ValidationException>();
    }

    [Fact]
    public async Task CreateAsync_WritesContractAuditLog()
    {
        var (_, service, _, _, _, audit) = CreateService();
        var contract = await service.CreateAsync(BookingId, OwnerId);

        audit.Entries.Should().ContainSingle(e =>
            e.Action == "Contract.Create"
            && e.ContractId == contract.Id
            && e.ActorId == OwnerId);
    }

    [Fact]
    public async Task SendForSigningAsync_WritesContractAuditLog()
    {
        var (_, service, _, _, _, audit) = CreateService();
        var contract = await service.CreateAsync(BookingId, OwnerId);

        await service.SendForSigningAsync(contract.Id, OwnerId);

        audit.Entries.Should().Contain(e => e.Action == "Contract.SendForSigning" && e.ContractId == contract.Id);
        var sent = audit.Entries.Single(e => e.Action == "Contract.SendForSigning");
        using var note = JsonDocument.Parse(sent.Note!);
        note.RootElement.GetProperty("ContractNumber").GetString().Should().Be(contract.ContractNumber);
        note.RootElement.GetProperty("Version").GetString().Should().Be(contract.Version);
    }

    [Fact]
    public async Task SendForSigning_IsIdempotent_WhenAlreadySent()
    {
        var (context, service, _, email, _, _) = CreateService();
        var contract = await service.CreateAsync(BookingId, OwnerId);
        context.ChangeTracker.Clear();

        // Tạo là gửi luôn nên gọi lại không gửi trùng mail.
        await service.SendForSigningAsync(contract.Id, OwnerId);

        var latest = await service.GetByIdAsync(contract.Id);
        latest!.Status.Should().Be(ContractStatus.PendingSigning);
        latest.SentAt.Should().NotBeNull();
        email.NotificationCount.Should().Be(2);
    }

    [Fact]
    public async Task SendForSigning_Rejects_WhenNotDraft()
    {
        var (context, service, _, _, _, _) = CreateService();
        var contract = await service.CreateAsync(BookingId, OwnerId);
        contract.Status = ContractStatus.Active;
        await context.SaveChangesAsync();
        context.ChangeTracker.Clear();

        var act = async () => await service.SendForSigningAsync(contract.Id, OwnerId);

        (await act.Should().ThrowAsync<ValidationException>()).Which
            .Errors.Should().Contain(e => e.Contains("Draft"));
    }

    [Fact]
    public async Task Extension_RequiresActiveOrOverdue()
    {
        var (context, service, _, _, _, _) = CreateService();
        var contract = await service.CreateAsync(BookingId, OwnerId);
        contract.Status = ContractStatus.Active;
        await context.SaveChangesAsync();
        context.ChangeTracker.Clear();

        await PreparePaidBookingForExtensionAsync(context);
        var act = async () => await service.CreateExtensionAsync(contract.Id, 2, OwnerId);

        await act.Should().NotThrowAsync();
    }

    [Fact]
    public async Task Extension_Rejects_Draft()
    {
        var (_, service, _, _, _, _) = CreateService();
        var contract = await service.CreateAsync(BookingId, OwnerId);

        var act = async () => await service.CreateExtensionAsync(contract.Id, 2, OwnerId);

        (await act.Should().ThrowAsync<ValidationException>()).Which
            .Errors.Should().Contain(e => e.Contains("Active") || e.Contains("Overdue"));
    }

    [Fact]
    public async Task Extension_SupersedesPrevious_AndAppendsPricing()
    {
        var (context, service, _, email, _, _) = CreateService();
        var contract = await service.CreateAsync(BookingId, OwnerId);
        contract.Status = ContractStatus.Active;
        await context.SaveChangesAsync();
        context.ChangeTracker.Clear();

        await PreparePaidBookingForExtensionAsync(context);
        var extension = await service.CreateExtensionAsync(contract.Id, 2, OwnerId);

        extension.Version.Should().Be("1.1");
        extension.Status.Should().Be(ContractStatus.PendingSigning);
        extension.SentAt.Should().NotBeNull();
        extension.OwnerSignStatus.Should().Be(ContractSignStatus.Unsigned);
        email.NotificationCount.Should().Be(5); // tạo là gửi luôn (2 mail) + gia hạn gửi ký (2 mail) + 1 email cọc bổ sung (bắt buộc PayOS vì ví không đủ / chưa có ví)

        var snapshot = Snapshot(extension)!;
        snapshot.Schedule.EndDate.Should().Be(new DateTime(2026, 10, 5, 18, 0, 0));
        snapshot.Schedule.TotalDays.Should().Be(5);
        snapshot.PricingDetails.Should().HaveCount(5);
        snapshot.Money.BasePrice.Should().Be(2_500_000m);
        snapshot.Money.TotalAmount.Should().Be(2_250_000m);

        var prev = await context.Contracts.AsNoTracking().FirstAsync(c => c.Id == contract.Id);
        prev.Status.Should().Be(ContractStatus.Superseded);

        var booking = await context.Bookings.AsNoTracking().FirstAsync(b => b.Id == BookingId);
        booking.EndDate.Should().Be(new DateTime(2026, 10, 5, 18, 0, 0));
        booking.TotalDays.Should().Be(5);
        booking.BasePrice.Should().Be(2_500_000m);
        booking.TotalAmount.Should().Be(2_250_000m);

        // Cọc mới theo 20% của tổng tiền gia hạn; khách không có ví nên chuyển sang PayOS pending + deadline.
        booking.DepositAmount.Should().Be(450_000m);
        booking.PaymentDueAt.Should().NotBeNull();
        var topUpPayment = await context.Payments.AsNoTracking().FirstAsync(p => p.BookingId == BookingId && p.Type == "BookingDepositTopUp");
        topUpPayment.Status.Should().Be("Pending");
        topUpPayment.Amount.Should().Be(150_000m);

        var pricing = await context.BookingPricingDetails.AsNoTracking()
            .Where(p => p.BookingId == BookingId)
            .OrderBy(p => p.RentalDate)
            .ToListAsync();
        pricing.Should().HaveCount(5);
        pricing.Last().RentalDate.Should().Be(new DateOnly(2026, 10, 5));
        pricing.Last().FinalDailyPrice.Should().Be(500_000m);
    }

    [Fact]
    public async Task Extension_TopUp_CollectedFromWallet_WhenBalanceEnough()
    {
        var (context, service, _, _, _, _) = CreateService();
        context.Wallets.Add(new Wallet { Id = 1, UserId = CustomerId, Balance = 1_000_000m, TotalEarned = 0, TotalSpent = 0 });
        await context.SaveChangesAsync();

        var contract = await service.CreateAsync(BookingId, OwnerId);
        contract.Status = ContractStatus.Active;
        await context.SaveChangesAsync();
        context.ChangeTracker.Clear();

        await PreparePaidBookingForExtensionAsync(context);
        var extension = await service.CreateExtensionAsync(contract.Id, 2, OwnerId);

        var wallet = await context.Wallets.AsNoTracking().FirstAsync(w => w.UserId == CustomerId);
        wallet.Balance.Should().Be(1_000_000m - 150_000m);
        wallet.TotalSpent.Should().Be(150_000m);

        var booking = await context.Bookings.AsNoTracking().FirstAsync(b => b.Id == BookingId);
        booking.DepositAmount.Should().Be(450_000m);
        booking.EscrowAmount.Should().Be(450_000m);
        booking.PaymentDueAt.Should().BeNull();

        var topUpPayment = await context.Payments.AsNoTracking().FirstAsync(p => p.BookingId == BookingId && p.Type == "BookingDepositTopUp");
        topUpPayment.Status.Should().Be("Paid");
        topUpPayment.Amount.Should().Be(150_000m);

        var walletTx = await context.WalletTransactions.AsNoTracking()
            .FirstAsync(t => t.WalletId == wallet.Id && t.Type == "BookingPayment");
        walletTx.Amount.Should().Be(-150_000m);
        walletTx.BalanceAfter.Should().Be(850_000m);
        _ = extension;
    }

    [Fact]
    public async Task CancelPendingExtension_RevertsBooking_AndRestoresPreviousContract()
    {
        var (context, service, _, _, _, _) = CreateService();
        var contract = await service.CreateAsync(BookingId, OwnerId);
        contract.Status = ContractStatus.Active;
        await context.SaveChangesAsync();
        context.ChangeTracker.Clear();

        await PreparePaidBookingForExtensionAsync(context);
        var extension = await service.CreateExtensionAsync(contract.Id, 3, OwnerId);
        context.ChangeTracker.Clear();

        var cancelled = await service.CancelPendingExtensionAsync(extension.Id, "Het han thanh toan");

        cancelled.Should().BeTrue();

        var cancelledContract = await service.GetByIdAsync(extension.Id);
        cancelledContract!.Status.Should().Be(ContractStatus.Cancelled);

        var previous = await context.Contracts.AsNoTracking().FirstAsync(c => c.Id == contract.Id);
        previous.Status.Should().Be(ContractStatus.Active);

        var booking = await context.Bookings.AsNoTracking().FirstAsync(b => b.Id == BookingId);
        booking.EndDate.Should().Be(new DateTime(2026, 10, 3, 18, 0, 0));
        booking.TotalDays.Should().Be(3);
        booking.BasePrice.Should().Be(1_500_000m);
        booking.TotalAmount.Should().Be(1_575_000m);
        booking.DepositAmount.Should().Be(300_000m);
        booking.PaymentDueAt.Should().BeNull();

        var topUpPayment = await context.Payments.AsNoTracking().FirstAsync(p => p.BookingId == BookingId && p.Type == "BookingDepositTopUp");
        topUpPayment.Status.Should().Be("Cancelled");

        var pricing = await context.BookingPricingDetails.AsNoTracking()
            .Where(p => p.BookingId == BookingId)
            .ToListAsync();
        pricing.Should().HaveCount(3);
    }

    [Fact]
    public async Task CancelPendingExtension_ReturnsFalse_ForNonExtensionContract()
    {
        var (context, service, _, _, _, _) = CreateService();
        var contract = await service.CreateAsync(BookingId, OwnerId);
        contract.Status = ContractStatus.Active;
        await context.SaveChangesAsync();
        context.ChangeTracker.Clear();

        // Trạng thái Active không phải PendingSigning → không thuộc phạm vi hủy yêu cầu gia hạn.
        var result = await service.CancelPendingExtensionAsync(contract.Id, "reason");

        result.Should().BeFalse();
        (await context.Contracts.AsNoTracking().FirstAsync(c => c.Id == contract.Id)).Status.Should().Be(ContractStatus.Active);
    }

    [Fact]
    public async Task CancelPendingExtension_WithPaidWalletTopUp_RefundsWalletAndRestoresEscrow()
    {
        var (context, service, _, _, _, _) = CreateService();
        context.Wallets.Add(new Wallet { Id = 1, UserId = CustomerId, Balance = 1_000_000m, TotalEarned = 0, TotalSpent = 0 });
        await context.SaveChangesAsync();

        var contract = await service.CreateAsync(BookingId, OwnerId);
        contract.Status = ContractStatus.Active;
        await context.SaveChangesAsync();

        await PreparePaidBookingForExtensionAsync(context);
        var extension = await service.CreateExtensionAsync(contract.Id, 2, OwnerId);
        (await context.Bookings.AsNoTracking().FirstAsync(b => b.Id == BookingId)).EscrowAmount.Should().Be(450_000m);
        context.ChangeTracker.Clear();

        var cancelled = await service.CancelPendingExtensionAsync(extension.Id, "Het han ky hop dong");

        cancelled.Should().BeTrue();

        var wallet = await context.Wallets.AsNoTracking().FirstAsync(w => w.UserId == CustomerId);
        wallet.Balance.Should().Be(1_000_000m);
        wallet.TotalSpent.Should().Be(0m);

        var booking = await context.Bookings.AsNoTracking().FirstAsync(b => b.Id == BookingId);
        booking.EscrowAmount.Should().Be(300_000m);

        var previous = await context.Contracts.AsNoTracking().FirstAsync(c => c.Id == contract.Id);
        previous.Status.Should().Be(ContractStatus.Active);

        var topUpPayment = await context.Payments.AsNoTracking().FirstAsync(p => p.BookingId == BookingId && p.Type == "BookingDepositTopUp");
        topUpPayment.Status.Should().Be("Refunded");
        topUpPayment.RefundedAt.Should().NotBeNull();
        topUpPayment.RefundedAmount.Should().Be(150_000m);

        var refundTx = await context.WalletTransactions.AsNoTracking()
            .FirstAsync(t => t.WalletId == wallet.Id && t.Type == "Refund");
        refundTx.IdempotencyKey.Should().Be($"ext_topup_refund_{BookingId}_{extension.Version}");
        refundTx.Amount.Should().Be(150_000m);
        refundTx.BalanceAfter.Should().Be(1_000_000m);
    }

    [Fact]
    public async Task CancelPendingExtension_WithPaidPayOsTopUp_RefundsWalletAndRestoresEscrow()
    {
        // Customer không có ví → gia hạn tạo cọc bổ sung qua PayOS (Pending, chưa có link).
        var (context, service, _, _, _, _) = CreateService();
        var contract = await service.CreateAsync(BookingId, OwnerId);
        contract.Status = ContractStatus.Active;
        await context.SaveChangesAsync();
        context.ChangeTracker.Clear();

        await PreparePaidBookingForExtensionAsync(context);
        var extension = await service.CreateExtensionAsync(contract.Id, 2, OwnerId);

        // Giả lập PayOS đã thu tiền: webhook đã nạp trung gian ví rồi giữ vào escrow.
        var topUp = await context.Payments.FirstAsync(p => p.BookingId == BookingId && p.Type == "BookingDepositTopUp");
        context.Wallets.Add(new Wallet { Id = 1, UserId = CustomerId, Balance = 0m, TotalEarned = 150_000m, TotalSpent = 150_000m });
        var booking = await context.Bookings.FirstAsync(b => b.Id == BookingId);
        booking.EscrowAmount = 450_000m;
        booking.PaymentDueAt = null;
        topUp.Status = "Paid";
        topUp.PaidAt = DateTime.UtcNow;
        await context.SaveChangesAsync();
        context.ChangeTracker.Clear();

        var cancelled = await service.CancelPendingExtensionAsync(extension.Id, "Het han ky hop dong");

        cancelled.Should().BeTrue();

        var wallet = await context.Wallets.AsNoTracking().FirstAsync(w => w.UserId == CustomerId);
        wallet.Balance.Should().Be(150_000m);

        var bookingAfter = await context.Bookings.AsNoTracking().FirstAsync(b => b.Id == BookingId);
        bookingAfter.EscrowAmount.Should().Be(300_000m);
        bookingAfter.DepositAmount.Should().Be(300_000m);

        var paidPayment = await context.Payments.AsNoTracking().FirstAsync(p => p.BookingId == BookingId && p.Type == "BookingDepositTopUp");
        paidPayment.Status.Should().Be("Refunded");
        paidPayment.RefundedAt.Should().NotBeNull();
        paidPayment.RefundedAmount.Should().Be(150_000m);

        var refundTx = await context.WalletTransactions.AsNoTracking()
            .FirstAsync(t => t.WalletId == wallet.Id && t.Type == "Refund");
        refundTx.IdempotencyKey.Should().Be($"ext_topup_refund_{BookingId}_{extension.Version}");
        refundTx.Amount.Should().Be(150_000m);
    }

    [Fact]
    public async Task CancelPendingExtension_WithPendingPayOsLink_CancelsLinkAtGatewayAndMarksPaymentCancelled()
    {
        var payOs = new FakePayOsService();
        var (context, service, _, _, _, _) = CreateService(payOsService: payOs);
        var contract = await service.CreateAsync(BookingId, OwnerId);
        contract.Status = ContractStatus.Active;
        await context.SaveChangesAsync();
        context.ChangeTracker.Clear();

        await PreparePaidBookingForExtensionAsync(context);
        var extension = await service.CreateExtensionAsync(contract.Id, 2, OwnerId);

        // PayOS link đã được tạo: thêm payment chờ thanh toán có OrderCode + GatewayTransactionId.
        var payOsLink = new Payment
        {
            BookingId = BookingId,
            PayerId = CustomerId,
            Type = "BookingDepositTopUp",
            Amount = 150_000m,
            Gateway = "PayOS",
            Status = "Pending",
            IdempotencyKey = $"payos_topup_ext_{BookingId}_{Guid.NewGuid():N}",
            OrderCode = 59900112233,
            GatewayTransactionId = "PAYLINK-123",
            ContractVersion = extension.Version,
        };
        context.Payments.Add(payOsLink);
        await context.SaveChangesAsync();
        context.ChangeTracker.Clear();

        var cancelled = await service.CancelPendingExtensionAsync(extension.Id, "Het han thanh toan");

        cancelled.Should().BeTrue();
        payOs.CancelledOrders.Should().Contain(59900112233L);

        var states = await context.Payments.AsNoTracking()
            .Where(p => p.BookingId == BookingId && p.Type == "BookingDepositTopUp")
            .Select(p => p.Status)
            .ToListAsync();
        states.Should().OnlyContain(s => s == "Cancelled");
    }

    private sealed class FakePayOsService : IPayOsService
    {
        public List<long> CancelledOrders { get; } = [];

        public Task CancelPaymentLinkAsync(long orderCode, string reason) { CancelledOrders.Add(orderCode); return Task.CompletedTask; }
        public Task<PaymentLinkResult> CreatePaymentLinkAsync(CreatePaymentLinkInput input) => throw new NotSupportedException();
        public Task<PayoutResult> CreatePayoutAsync(CreatePayoutInput input) => throw new NotSupportedException();
        public Task<PaymentLinkInfo> GetPaymentLinkInfoAsync(long orderCode) => throw new NotSupportedException();
        public Task<decimal> GetPayoutBalanceAsync() => throw new NotSupportedException();
        public Task<PayoutInfo> GetPayoutInfoAsync(string payoutId) => throw new NotSupportedException();
        public Task<bool> VerifyWebhookSignatureAsync(string rawBody) => Task.FromResult(false);
    }

    [Fact]
    public async Task Extension_Rejects_WhenNotLatestVersion()
    {
        var (context, service, _, _, _, _) = CreateService();
        var contract = await service.CreateAsync(BookingId, OwnerId);
        contract.Status = ContractStatus.Active;
        await context.SaveChangesAsync();
        context.ChangeTracker.Clear();

        await PreparePaidBookingForExtensionAsync(context);
        var extension = await service.CreateExtensionAsync(contract.Id, 2, OwnerId);
        context.ChangeTracker.Clear();

        var act = async () => await service.CreateExtensionAsync(contract.Id, 2, OwnerId);

        (await act.Should().ThrowAsync<ValidationException>()).Which
            .Errors.Should().Contain(e => e.Contains("mới nhất"));
        _ = extension;
    }

    [Fact]
    public async Task VerifySignOtp_RejectsNonParty()
    {
        var (context, service, _, _, _, _) = CreateService();
        var contract = await service.CreateAsync(BookingId, OwnerId);
        context.ChangeTracker.Clear();
        await service.SendForSigningAsync(contract.Id, OwnerId);
        context.ChangeTracker.Clear();

        var act = async () => await service.VerifySignOtpAsync(contract.Id, 999_999, "123456", "1.2.3.4");

        (await act.Should().ThrowAsync<ValidationException>()).Which
            .Errors.Should().Contain(e => e.Contains("không phải"));
    }

    [Fact]
    public async Task VerifySignOtp_ActivatesAfterBothPartiesSign()
    {
        var (context, service, _, _, _, _) = CreateService();
        var contract = await service.CreateAsync(BookingId, OwnerId);
        context.ChangeTracker.Clear();
        await service.SendForSigningAsync(contract.Id, OwnerId);
        context.ChangeTracker.Clear();

        await service.VerifySignOtpAsync(contract.Id, OwnerId, "123456", "1.2.3.4");

        var ownerSigned = await service.GetByIdAsync(contract.Id);
        ownerSigned!.OwnerSignStatus.Should().Be(ContractSignStatus.Signed);
        ownerSigned.OwnerSignedByIp.Should().Be("1.2.3.4");
        ownerSigned.Status.Should().Be(ContractStatus.PendingSigning);

        context.ChangeTracker.Clear();
        await service.VerifySignOtpAsync(contract.Id, CustomerId, "123456", "5.6.7.8");

        var active = await service.GetByIdAsync(contract.Id);
        active!.CustomerSignStatus.Should().Be(ContractSignStatus.Signed);
        active.CustomerSignedByIp.Should().Be("5.6.7.8");
        active.Status.Should().Be(ContractStatus.Active);
    }

    [Fact]
    public async Task VerifySignOtp_RejectsReSignBySameParty()
    {
        var (context, service, _, _, _, _) = CreateService();
        var contract = await service.CreateAsync(BookingId, OwnerId);
        context.ChangeTracker.Clear();
        await service.SendForSigningAsync(contract.Id, OwnerId);
        context.ChangeTracker.Clear();

        await service.VerifySignOtpAsync(contract.Id, OwnerId, "123456", "1.2.3.4");
        context.ChangeTracker.Clear();

        var act = async () => await service.VerifySignOtpAsync(contract.Id, OwnerId, "123456", "1.2.3.4");

        (await act.Should().ThrowAsync<ValidationException>()).Which
            .Errors.Should().Contain(e => e.Contains("đã ký"));
    }

    [Fact]
    public async Task CancelLiveForBooking_CancelsUnsignedContracts()
    {
        var (context, service, _, _, _, _) = CreateService();
        var contract = await service.CreateAsync(BookingId, OwnerId);
        context.ChangeTracker.Clear();

        await service.CancelLiveForBookingAsync(BookingId, "Chu xe huy", OwnerId);

        var after = await context.Contracts.AsNoTracking().FirstAsync(c => c.Id == contract.Id);
        after.Status.Should().Be(ContractStatus.Cancelled);
        after.CancelReason.Should().Be("Chu xe huy");
        after.CancelledBy.Should().Be(OwnerId);
        after.CancelledAt.Should().NotBeNull();
    }

    [Fact]
    public async Task CancelLiveForBooking_TerminatesActiveContracts()
    {
        var (context, service, _, _, _, _) = CreateService();
        var contract = await service.CreateAsync(BookingId, OwnerId);
        contract.Status = ContractStatus.Active;
        await context.SaveChangesAsync();
        context.ChangeTracker.Clear();

        await service.CancelLiveForBookingAsync(BookingId, "Chấm dứt chuyến thuê", OwnerId);

        var after = await context.Contracts.AsNoTracking().FirstAsync(c => c.Id == contract.Id);
        after.Status.Should().Be(ContractStatus.Terminated);
    }

    [Fact]
    public async Task CompleteLiveForBooking_CompletesOnlyActiveContracts()
    {
        var (context, service, _, _, _, _) = CreateService();
        var contract = await service.CreateAsync(BookingId, OwnerId);
        await service.CompleteLiveForBookingAsync(BookingId, null);

        var unsigned = await context.Contracts.AsNoTracking().FirstAsync(c => c.Id == contract.Id);
        unsigned.Status.Should().Be(ContractStatus.PendingSigning);

        contract.Status = ContractStatus.Active;
        context.Contracts.Update(contract);
        await context.SaveChangesAsync();
        context.ChangeTracker.Clear();

        await service.CompleteLiveForBookingAsync(BookingId, null);

        var after = await context.Contracts.AsNoTracking().FirstAsync(c => c.Id == contract.Id);
        after.Status.Should().Be(ContractStatus.Completed);
        after.CompletedBy.Should().BeNull();
        after.CompletedAt.Should().NotBeNull();
    }

    [Fact]
    public async Task CancelContract_Allows_UnsignedContract()
    {
        var (context, service, _, _, notifications, _) = CreateService();
        var contract = await service.CreateAsync(BookingId, OwnerId);
        context.ChangeTracker.Clear();

        await service.CancelContractAsync(contract.Id, OwnerId, "Sai thong tin so huu");

        var after = await context.Contracts.AsNoTracking().FirstAsync(c => c.Id == contract.Id);
        after.Status.Should().Be(ContractStatus.Cancelled);
        after.CancelReason.Should().Be("Sai thong tin so huu");
        after.CancelledBy.Should().Be(OwnerId);
        after.CancelledAt.Should().NotBeNull();

        notifications.Created.Should().HaveCount(2);
        notifications.Created.Should().OnlyContain(n => n.Channel == "InApp");
    }

    [Fact]
    public async Task CancelContract_Rejects_NonDraft()
    {
        var (context, service, _, _, _, _) = CreateService();
        var contract = await service.CreateAsync(BookingId, OwnerId);
        contract.Status = ContractStatus.Active;
        await context.SaveChangesAsync();
        context.ChangeTracker.Clear();

        var act = async () => await service.CancelContractAsync(contract.Id, OwnerId, "huy");

        (await act.Should().ThrowAsync<ValidationException>()).Which
            .Errors.Should().Contain(e => e.Contains("Draft"));
    }

    [Fact]
    public async Task LifecycleNotifications_AreSentInApp_WhenContractActivates()
    {
        var (context, service, _, _, notifications, _) = CreateService();
        var contract = await service.CreateAsync(BookingId, OwnerId);
        context.ChangeTracker.Clear();
        await service.SendForSigningAsync(contract.Id, OwnerId);
        context.ChangeTracker.Clear();

        await service.VerifySignOtpAsync(contract.Id, OwnerId, "123456", "1.2.3.4");
        context.ChangeTracker.Clear();
        await service.VerifySignOtpAsync(contract.Id, CustomerId, "123456", "5.6.7.8");

        notifications.Created.Should().HaveCount(2);
        notifications.Created.Should().OnlyContain(
            n => n.Type == "Contract" && n.Channel == "InApp" && n.DataJson!.Contains("ContractActive"));
        notifications.Created.Select(n => n.UserId).Should().BeEquivalentTo([OwnerId, CustomerId]);
    }

    [Fact]
    public async Task LifecycleNotifications_AreSentInApp_WhenCompleted()
    {
        var (context, service, _, _, notifications, _) = CreateService();
        var contract = await service.CreateAsync(BookingId, OwnerId);
        contract.Status = ContractStatus.Active;
        context.Contracts.Update(contract);
        await context.SaveChangesAsync();
        context.ChangeTracker.Clear();

        await service.CompleteLiveForBookingAsync(BookingId, null);

        notifications.Created.Should().HaveCount(2);
        notifications.Created.Should().OnlyContain(n => n.DataJson!.Contains("ContractCompleted"));
    }

    [Fact]
    public async Task LifecycleNotifications_AreSentInApp_WhenCancelledViaBooking()
    {
        var (context, service, _, _, notifications, _) = CreateService();
        var contract = await service.CreateAsync(BookingId, OwnerId);
        context.ChangeTracker.Clear();

        await service.CancelLiveForBookingAsync(BookingId, "Khach huy booking", CustomerId);

        notifications.Created.Should().HaveCount(2);
        notifications.Created.Should().OnlyContain(n => n.DataJson!.Contains("ContractCancelled"));
    }

    [Fact]
    public async Task ExportPdf_ReturnsPdfBytes_WhenSignedByBothParties()
    {
        var (context, service, _, _, _, _) = CreateService();
        var contract = await service.CreateAsync(BookingId, OwnerId);
        context.ChangeTracker.Clear();
        await service.SendForSigningAsync(contract.Id, OwnerId);
        context.ChangeTracker.Clear();
        await service.VerifySignOtpAsync(contract.Id, OwnerId, "123456", "1.2.3.4");
        context.ChangeTracker.Clear();
        await service.VerifySignOtpAsync(contract.Id, CustomerId, "123456", "5.6.7.8");

        var pdf = await service.ExportPdfAsync(contract.Id);

        pdf.Should().NotBeEmpty();
    }

    [Fact]
    public async Task ExportPdf_Rejects_WhenNotSignedByBothParties()
    {
        var (context, service, _, _, _, _) = CreateService();
        var contract = await service.CreateAsync(BookingId, OwnerId);
        context.ChangeTracker.Clear();
        await service.SendForSigningAsync(contract.Id, OwnerId);
        context.ChangeTracker.Clear();
        await service.VerifySignOtpAsync(contract.Id, OwnerId, "123456", "1.2.3.4");

        var act = async () => await service.ExportPdfAsync(contract.Id);

        (await act.Should().ThrowAsync<ValidationException>()).Which
            .Errors.Should().Contain(e => e.Contains("ký"));
    }

    [Fact]
    public async Task GetContent_Throws_WhenMissingContract()
    {
        var (_, service, _, _, _, _) = CreateService();

        var act = async () => await service.GetContentAsync(999_999);

        await act.Should().ThrowAsync<NotFoundException>();
    }

    [Fact]
    public async Task OtpRepository_FiltersByEntityId()
    {
        var options = new DbContextOptionsBuilder<AppDbContext>()
            .UseInMemoryDatabase(Guid.NewGuid().ToString())
            .Options;
        await using var context = new AppDbContext(options);
        var repo = new OtpCodeRepository(context);
        context.OtpCodes.Add(new OtpCode { Id = 1, Email = "x@example.com", Purpose = OtpPurpose.ContractView.ToString(), EntityId = BookingId, OtpCodeHash = "h1", ExpiresAt = DateTime.UtcNow.AddMinutes(5) });
        context.OtpCodes.Add(new OtpCode { Id = 2, Email = "x@example.com", Purpose = OtpPurpose.ContractView.ToString(), EntityId = BookingId + 1, OtpCodeHash = "h2", ExpiresAt = DateTime.UtcNow.AddMinutes(5) });
        await context.SaveChangesAsync();

        var scoped = await repo.GetLatestAsync("x@example.com", OtpPurpose.ContractView, entityId: BookingId + 1);

        scoped.Should().NotBeNull();
        scoped!.EntityId.Should().Be(BookingId + 1);
        scoped.OtpCodeHash.Should().Be("h2");
    }

    [Fact]
    public async Task CancellingSecondExtension_RefundsOnlyItsOwnPayment()
    {
        var (context, service, _, _, _, _) = CreateService();
        context.Wallets.Add(new Wallet { UserId = CustomerId, Balance = 1_000_000m });
        var original = await service.CreateAsync(BookingId, OwnerId);
        original.Status = ContractStatus.Active;
        await PreparePaidBookingForExtensionAsync(context);
        var first = await service.CreateExtensionAsync(original.Id, 2, OwnerId);
        first.Status = ContractStatus.Active;
        await context.SaveChangesAsync();
        var second = await service.CreateExtensionAsync(first.Id, 1, OwnerId);
        context.ChangeTracker.Clear();
        await service.CancelContractAsync(second.Id, OwnerId, "Cancel latest extension");
        Assert.Equal(850_000m, (await context.Wallets.SingleAsync()).Balance);
        Assert.Equal(450_000m, (await context.Bookings.SingleAsync()).EscrowAmount);
        Assert.Equal(450_000m, (await context.Bookings.SingleAsync()).DepositAmount);
        Assert.Equal("Paid", (await context.Payments.SingleAsync(p => p.ContractVersion == first.Version)).Status);
        Assert.Equal("Refunded", (await context.Payments.SingleAsync(p => p.ContractVersion == second.Version)).Status);
        Assert.Equal(ContractStatus.Active, (await context.Contracts.SingleAsync(c => c.Id == first.Id)).Status);
    }

    [Fact]
    public async Task UnpaidExtension_CannotBeSigned()
    {
        var (context, service, _, _, _, _) = CreateService();
        var original = await service.CreateAsync(BookingId, OwnerId);
        original.Status = ContractStatus.Active;
        await PreparePaidBookingForExtensionAsync(context);
        var extension = await service.CreateExtensionAsync(original.Id, 2, OwnerId);
        await Assert.ThrowsAsync<ValidationException>(() => service.VerifySignOtpAsync(extension.Id, OwnerId, "123456"));
        Assert.Equal(ContractStatus.PendingSigning, extension.Status);
        Assert.Equal(ContractSignStatus.Unsigned, extension.OwnerSignStatus);
    }

}
