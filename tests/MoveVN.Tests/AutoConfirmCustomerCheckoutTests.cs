using FluentAssertions;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Logging.Abstractions;
using MoveVN.Application.Modules.Bookings.Services;
using MoveVN.Application.Modules.SystemConfigs.DTOs;
using MoveVN.Application.Modules.SystemConfigs.Interfaces;
using MoveVN.Domain.Entities;
using MoveVN.Infrastructure.Persistence;
using MoveVN.Infrastructure.Persistence.Repositories;
using MoveVN.Infrastructure.Persistence.Repositories.Bookings;
using MoveVN.Infrastructure.Persistence.Repositories.Disputes;
using Xunit;

namespace MoveVN.Tests;

/// <summary>
/// Booking Returning (đã có biên bản trả) mà khách không xác nhận: sau thời gian chờ
/// (checkout_customer_auto_confirm_hours, mặc định 72h) hệ thống tự xác nhận thay khách
/// khi không có tranh chấp/yêu cầu hỗ trợ đang mở và biên bản không cần sửa.
/// </summary>
public partial class BookingServiceStaffCheckInTests
{
    private sealed class FakeSystemConfigService : ISystemConfigService
    {
        public int CheckoutCustomerAutoConfirmHours { get; set; } = 72;
        public bool CheckoutCustomerAutoConfirmEnabled { get; set; } = true;

        public Task<IReadOnlyList<SystemConfigResponse>> GetAllAsync(CancellationToken cancellationToken = default)
            => throw new NotSupportedException();
        public Task<IReadOnlyList<SystemConfigResponse>> UpdateAsync(UpdateSystemConfigRequest request, long? updatedBy, CancellationToken cancellationToken = default)
            => throw new NotSupportedException();
        public Task<string> GetStringAsync(string key, string fallback, CancellationToken cancellationToken = default)
            => Task.FromResult(fallback);
        public Task<int> GetIntAsync(string key, int fallback, CancellationToken cancellationToken = default)
            => Task.FromResult(key == SystemConfigKeys.CheckoutCustomerAutoConfirmHours ? CheckoutCustomerAutoConfirmHours : fallback);
        public Task<decimal> GetDecimalAsync(string key, decimal fallback, CancellationToken cancellationToken = default)
            => Task.FromResult(fallback);
        public Task<bool> GetBoolAsync(string key, bool fallback, CancellationToken cancellationToken = default)
            => Task.FromResult(key == SystemConfigKeys.CheckoutCustomerAutoConfirmEnabled ? CheckoutCustomerAutoConfirmEnabled : fallback);
    }

    private sealed class CapturingAuditLogService : MoveVN.Application.Modules.AuditLogs.Interfaces.IAuditLogService
    {
        public List<(string? Action, long? EntityId, string? ActorRole)> Logged { get; } = [];

        public Task LogAsync(long? actorId, string actorRole, string action,
            string entityType, long? entityId,
            object? oldValue = null, object? newValue = null,
            string? ipAddress = null, CancellationToken ct = default)
        {
            Logged.Add((action, entityId, actorRole));
            return Task.CompletedTask;
        }

        public Task<(List<MoveVN.Domain.Documents.AuditLogDocument> Items, int TotalCount)> GetPagedAsync(
            string? entityType, string? action, DateTime? from, DateTime? to,
            int page, int pageSize, CancellationToken ct = default)
            => throw new NotSupportedException();
    }

    private static (BookingService Service, AppDbContext Context, Booking Booking, CapturingAuditLogService Audit) CreateAutoConfirmService(
        string status = "Returning",
        bool seedCheckOut = true,
        bool requiresRevision = false,
        bool openDispute = false,
        bool openSupport = false,
        DateTime? updatedAt = null,
        bool seedFee = false,
        int configHours = 72)
    {
        var options = new DbContextOptionsBuilder<AppDbContext>()
            .UseInMemoryDatabase(Guid.NewGuid().ToString())
            .ConfigureWarnings(w => w.Ignore(Microsoft.EntityFrameworkCore.Diagnostics.InMemoryEventId.TransactionIgnoredWarning))
            .Options;
        var context = new AppDbContext(options);

        context.Users.Add(new User { Id = CustomerId, Email = "customer@example.com", FullName = "Khach Hang", Status = "Active", CreatedAt = DateTime.UtcNow });

        var booking = new Booking
        {
            Id = BookingId,
            BookingCode = "BK-AUTOCO",
            CustomerId = CustomerId,
            OwnerId = OwnerId,
            VehicleId = 91,
            StartDate = DateTime.UtcNow.AddDays(-5),
            EndDate = DateTime.UtcNow.AddDays(-2),
            TotalDays = 3,
            BasePrice = 1_500_000m,
            PlatformFee = 75_000m,
            DepositAmount = 300_000m,
            TotalAmount = 1_575_000m,
            PickupAddress = "Ha Noi",
            ReturnAddress = "Ha Noi",
            Status = status,
            RiskScore = 0,
            CreatedAt = DateTime.UtcNow.AddDays(-6),
            UpdatedAt = updatedAt ?? DateTime.UtcNow.AddHours(-80),
            EscrowStatus = "Held",
            EscrowAmount = 300_000m,
            EscrowHeldAt = DateTime.UtcNow.AddDays(-5),
        };
        context.Bookings.Add(booking);

        if (seedCheckOut)
        {
            context.InspectionReports.Add(new InspectionReport
            {
                Id = 301,
                BookingId = BookingId,
                Type = "CheckOut",
                StaffId = OwnerId,
                OdometerKm = 1200,
                FuelLevel = "Half",
                RequiresRevision = requiresRevision,
                CreatedAt = DateTime.UtcNow.AddHours(-80),
            });
        }

        if (seedFee)
        {
            context.BookingSurcharges.Add(new BookingSurcharge
            {
                Id = 401,
                BookingId = BookingId,
                BookingSurchargeTermId = 501,
                FeeType = "LateReturn",
                Name = "Phí trả trễ",
                CalculationMethod = "PerDay",
                UnitPrice = 100_000m,
                Quantity = 2,
                Amount = 200_000m,
                Status = "PendingConfirmation",
                CreatedAt = DateTime.UtcNow.AddHours(-80),
                UpdatedAt = DateTime.UtcNow.AddHours(-80),
            });
        }

        if (openDispute)
        {
            context.Disputes.Add(new Dispute
            {
                Id = 601,
                BookingId = BookingId,
                OpenedBy = CustomerId,
                Status = "Open",
            });
        }

        if (openSupport)
        {
            context.SupportTickets.Add(new SupportTicket
            {
                Id = 701,
                BookingId = BookingId,
                UserId = CustomerId,
                TicketNumber = "TKT-AUTOCO",
                Category = "Booking",
                Subject = "Ho tro tra xe",
                Status = "Open",
            });
        }

        context.SaveChanges();

        var config = new FakeSystemConfigService { CheckoutCustomerAutoConfirmHours = configHours };
        var audit = new CapturingAuditLogService();
        var service = new BookingService(
            new BookingRepository(context),
            null!,
            new UserRepository(context, null!),
            new FakeBookingRiskScorer(),
            new FakeNotificationService(),
            new FakeRedisLockService(),
            null!,
            new FakeDisputeBookingWalletService(),
            new DisputeRepository(context),
            null!,
            null!,
            null!,
            config,
            NullLogger<BookingService>.Instance,
            null!,
            null!,
            new AuditLogRepository(context),
            audit);

        return (service, context, booking, audit);
    }

    [Fact]
    public async Task AutoConfirmCustomerCheckout_ReturningWithStaleReport_MovesToReturnedAndMarksFeesUnpaid()
    {
        var (service, context, _, audit) = CreateAutoConfirmService(seedFee: true);

        var confirmed = await service.AutoConfirmCustomerCheckoutAsync(50);

        confirmed.Should().Be(1);
        var booking = await context.Bookings.AsNoTracking().SingleAsync(b => b.Id == BookingId);
        booking.Status.Should().Be("Returned");
        booking.ReturnedAt.Should().NotBeNull();

        var fee = await context.BookingSurcharges.AsNoTracking().SingleAsync(f => f.BookingId == BookingId);
        fee.Status.Should().Be("Unpaid");

        var history = await context.BookingStatusHistory.AsNoTracking().SingleAsync(h => h.BookingId == BookingId);
        history.ToStatus.Should().Be("Returned");
        history.Note.Should().Contain("tự xác nhận");

        audit.Logged.Should().Contain(l => l.Action == "Booking.AutoCheckoutConfirm"
            && l.EntityId == BookingId && l.ActorRole == "System");
    }

    [Fact]
    public async Task AutoConfirmCustomerCheckout_WithOpenDispute_Skips()
    {
        var (service, context, _, _) = CreateAutoConfirmService(openDispute: true);

        var confirmed = await service.AutoConfirmCustomerCheckoutAsync(50);

        confirmed.Should().Be(0);
        (await context.Bookings.AsNoTracking().SingleAsync(b => b.Id == BookingId)).Status.Should().Be("Returning");
    }

    [Fact]
    public async Task AutoConfirmCustomerCheckout_WithRequiresRevision_Skips()
    {
        var (service, context, _, _) = CreateAutoConfirmService(requiresRevision: true);

        var confirmed = await service.AutoConfirmCustomerCheckoutAsync(50);

        confirmed.Should().Be(0);
        (await context.Bookings.AsNoTracking().SingleAsync(b => b.Id == BookingId)).Status.Should().Be("Returning");
    }

    [Fact]
    public async Task AutoConfirmCustomerCheckout_RecentlyUpdated_Skips()
    {
        var (service, context, _, _) = CreateAutoConfirmService(updatedAt: DateTime.UtcNow.AddHours(-1));

        var confirmed = await service.AutoConfirmCustomerCheckoutAsync(50);

        confirmed.Should().Be(0);
        (await context.Bookings.AsNoTracking().SingleAsync(b => b.Id == BookingId)).Status.Should().Be("Returning");
    }

    [Fact]
    public async Task AutoConfirmCustomerCheckout_WithOpenSupportTicket_Skips()
    {
        var (service, context, _, _) = CreateAutoConfirmService(openSupport: true);

        var confirmed = await service.AutoConfirmCustomerCheckoutAsync(50);

        confirmed.Should().Be(0);
        (await context.Bookings.AsNoTracking().SingleAsync(b => b.Id == BookingId)).Status.Should().Be("Returning");
    }

    [Fact]
    public async Task AutoConfirmCustomerCheckout_WithoutCheckoutReport_Skips()
    {
        var (service, context, _, _) = CreateAutoConfirmService(seedCheckOut: false);

        var confirmed = await service.AutoConfirmCustomerCheckoutAsync(50);

        confirmed.Should().Be(0);
        (await context.Bookings.AsNoTracking().SingleAsync(b => b.Id == BookingId)).Status.Should().Be("Returning");
    }

    [Fact]
    public async Task AutoConfirmCustomerCheckout_NotReturning_Skips()
    {
        var (service, context, _, _) = CreateAutoConfirmService(status: "Returned");

        var confirmed = await service.AutoConfirmCustomerCheckoutAsync(50);

        confirmed.Should().Be(0);
        (await context.Bookings.AsNoTracking().SingleAsync(b => b.Id == BookingId)).Status.Should().Be("Returned");
    }
}
