using FluentAssertions;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Logging.Abstractions;
using MoveVN.Application.Common.Interfaces;
using MoveVN.Application.Interfaces;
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

/// <summary>
/// L3: booking Completed nhưng thiếu biên bản check-out khiến escrow bị kẹt.
/// Luồng quyết toán tự động không được tự giải ngân (thiếu điều kiện), nhưng PHẢI
/// cảnh báo nhân viên thay vì bỏ qua im lặng mỗi lần quét.
/// </summary>
public partial class BookingServiceStaffCheckInTests
{
    private sealed class CapturingNotificationService : INotificationService
    {
        public List<CreateNotificationRequest> Created { get; } = [];

        public Task<NotificationResponse> CreateAsync(CreateNotificationRequest request, CancellationToken cancellationToken = default)
        {
            Created.Add(request);
            return Task.FromResult(new NotificationResponse());
        }

        public Task<MoveVN.Application.Common.Models.PagedResult<NotificationResponse>> GetMineAsync(bool? unreadOnly, int page, int pageSize, CancellationToken cancellationToken = default, string? lang = null, string? category = null) => throw new NotSupportedException();
        public Task<NotificationUnreadCountResponse> GetUnreadCountAsync(CancellationToken cancellationToken = default) => throw new NotSupportedException();
        public Task<NotificationResponse> MarkAsReadAsync(long id, CancellationToken cancellationToken = default, string? lang = null) => throw new NotSupportedException();
        public Task<MarkAllNotificationsReadResponse> MarkAllAsReadAsync(CancellationToken cancellationToken = default) => throw new NotSupportedException();
        public Task<BroadcastNotificationResponse> BroadcastAsync(BroadcastNotificationRequest request, CancellationToken cancellationToken = default) => throw new NotSupportedException();
    }

    private sealed class PlaceholderContractService : IContractService
    {
        public Task CompleteLiveForBookingAsync(long bookingId, long? completedBy, CancellationToken cancellationToken = default) => Task.CompletedTask;
        public Task<bool> HasActiveContractAsync(long bookingId, CancellationToken cancellationToken = default) => Task.FromResult(false);
        public Task<Contract> CreateAsync(long bookingId, long createdBy, CancellationToken cancellationToken = default) => throw new NotSupportedException();
        public Task<Contract> CreateExtensionAsync(long previousContractId, int additionalDays, long createdBy, CancellationToken cancellationToken = default) => throw new NotSupportedException();
        public Task<bool> CancelPendingExtensionAsync(long contractId, string? reason, CancellationToken cancellationToken = default) => throw new NotSupportedException();
        public Task<bool> CancelPendingExtensionForBookingAsync(long bookingId, string? reason, CancellationToken cancellationToken = default) => throw new NotSupportedException();
        public Task SendForSigningAsync(long contractId, long senderId, CancellationToken cancellationToken = default) => throw new NotSupportedException();
        public Task SendViewOtpAsync(long contractId, long userId, string? ipAddress, CancellationToken cancellationToken = default) => throw new NotSupportedException();
        public Task<ContractContentDto> VerifyViewOtpAsync(long contractId, long userId, string otp, CancellationToken cancellationToken = default) => throw new NotSupportedException();
        public Task<ContractContentDto> GetContentWithGrantAsync(long contractId, long userId, CancellationToken cancellationToken = default) => throw new NotSupportedException();
        public Task<ContractContentDto> VerifyViewPinAsync(long contractId, long userId, string pinCode, CancellationToken cancellationToken = default) => throw new NotSupportedException();
        public Task EnsureViewGrantedAsync(long contractId, long userId, CancellationToken cancellationToken = default) => throw new NotSupportedException();
        public Task SendSignOtpAsync(long contractId, long userId, string? ipAddress, CancellationToken cancellationToken = default) => throw new NotSupportedException();
        public Task VerifySignOtpAsync(long contractId, long userId, string otp, string? ipAddress = null, CancellationToken cancellationToken = default) => throw new NotSupportedException();
        public Task<ContractContentDto> GetContentAsync(long contractId, CancellationToken cancellationToken = default) => throw new NotSupportedException();
        public Task<byte[]> ExportPdfAsync(long contractId, CancellationToken cancellationToken = default) => throw new NotSupportedException();
        public Task<Contract?> GetByIdAsync(long id, CancellationToken cancellationToken = default) => throw new NotSupportedException();
        public Task<List<Contract>> GetByBookingAsync(long bookingId, CancellationToken cancellationToken = default) => throw new NotSupportedException();
        public Task CancelLiveForBookingAsync(long bookingId, string reason, long? cancelledBy, CancellationToken cancellationToken = default) => throw new NotSupportedException();
        public Task CancelContractAsync(long contractId, long cancelledBy, string reason, CancellationToken cancellationToken = default) => throw new NotSupportedException();
    }

    [Fact]
    public async Task AutoRelease_CompletedHeldWithoutCheckout_EscalatesToStaffAndDoesNotRelease()
    {
        var options = new DbContextOptionsBuilder<AppDbContext>()
            .UseInMemoryDatabase(Guid.NewGuid().ToString())
            .ConfigureWarnings(w => w.Ignore(Microsoft.EntityFrameworkCore.Diagnostics.InMemoryEventId.TransactionIgnoredWarning))
            .Options;
        var context = new AppDbContext(options);

        const long staffId = 9001;
        context.Roles.Add(new Role { Id = 7, Name = "Staff" });
        context.UserRoles.Add(new UserRole { Id = 1, UserId = staffId, RoleId = 7 });
        context.Users.Add(new User { Id = staffId, Email = "staff@test.com", FullName = "Staff", Status = "Active" });
        context.Bookings.Add(new Booking
        {
            Id = 4242, BookingCode = "BK-STUCK", CustomerId = CustomerId, OwnerId = OwnerId, VehicleId = 91,
            StartDate = DateTime.UtcNow.AddDays(-5), EndDate = DateTime.UtcNow.AddDays(-2),
            TotalDays = 3, BasePrice = 1_500_000m, DepositAmount = 300_000m, TotalAmount = 1_575_000m,
            Status = "Completed", CompletedAt = DateTime.UtcNow.AddHours(-72),
            EscrowStatus = "Held", EscrowAmount = 300_000m, EscrowHeldAt = DateTime.UtcNow.AddDays(-5),
            CreatedAt = DateTime.UtcNow.AddDays(-6), UpdatedAt = DateTime.UtcNow.AddDays(-2),
        });
        await context.SaveChangesAsync();

        var notifications = new CapturingNotificationService();
        var service = new BookingService(
            new BookingRepository(context), null!, new UserRepository(context, null!), new FakeBookingRiskScorer(),
            notifications, new FakeRedisLockService(), null!, new FakeDisputeBookingWalletService(),
            new DisputeRepository(context), null!, null!, null!, null!,
            NullLogger<BookingService>.Instance, null!, new PlaceholderContractService(),
            new AuditLogRepository(context), new NoopAuditLogService());

        var released = await service.AutoReleaseCompletedEscrowAsync(50);

        released.Should().Be(0);
        var booking = await context.Bookings.AsNoTracking().SingleAsync(b => b.Id == 4242);
        booking.EscrowStatus.Should().Be("Held");
        notifications.Created.Should().Contain(n =>
            n.UserId == staffId
            && n.DeduplicationKey != null
            && n.DeduplicationKey.Contains("StuckEscrowMissingCheckout"));
    }
}
