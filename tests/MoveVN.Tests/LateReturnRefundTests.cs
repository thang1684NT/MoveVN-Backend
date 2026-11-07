using System.Reflection;
using FluentAssertions;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging.Abstractions;
using MoveVN.Api.Services;
using MoveVN.Application.Interfaces;
using MoveVN.Application.Modules.Bookings.Interfaces;
using MoveVN.Application.Modules.Contracts.Interfaces;
using MoveVN.Application.Modules.Disputes.Interfaces;
using MoveVN.Application.Modules.Notifications.Interfaces;
using MoveVN.Application.Modules.SystemConfigs.Interfaces;
using MoveVN.Domain.Entities;
using MoveVN.Infrastructure.Persistence.Repositories;
using MoveVN.Infrastructure.Persistence.Repositories.Bookings;
using MoveVN.Infrastructure.Persistence.Repositories.Disputes;

namespace MoveVN.Tests;

public partial class BookingWalletServiceTests
{
    public class CheckoutProxy : DispatchProxy
    {
        public Func<MethodInfo, object?[]?, object?> Handler { get; set; } = null!;
        protected override object? Invoke(MethodInfo? method, object?[]? args) => Handler(method!, args);
    }

    [Fact]
    public async Task PreviousLateReturn_AutoCancellationRefundsEntireDeposit_EvenAfterPreviousTripCompleted()
    {
        var (wallet, db) = CreateService(Guid.NewGuid().ToString());
        var next = await SeedDepositPaidBookingAsync(db, DateTime.UtcNow.AddHours(-25));
        var held = next.EscrowAmount;
        var initialBalance = (await db.Wallets.SingleAsync(w => w.UserId == CustomerId)).Balance;
        db.Bookings.Add(new Booking
        {
            Id = 998, VehicleId = next.VehicleId, Status = "Completed",
            StartDate = next.StartDate.AddDays(-2), EndDate = next.StartDate
        });
        db.InspectionReports.Add(new InspectionReport
        {
            BookingId = 998, Type = "CheckOut", ActualReturnAt = next.StartDate.AddHours(3)
        });
        await db.SaveChangesAsync();
        var contracts = DispatchProxy.Create<IContractService, CheckoutProxy>();
        ((CheckoutProxy)contracts).Handler = (m, _) => m.Name switch
        {
            nameof(IContractService.CancelLiveForBookingAsync) => Task.CompletedTask,
            // Không có gia hạn chờ ký trong kịch bản hủy tự động do trả muộn.
            nameof(IContractService.CancelPendingExtensionForBookingAsync) => Task.FromResult(false),
            _ => throw new NotSupportedException(m.Name),
        };
        var config = DispatchProxy.Create<ISystemConfigService, CheckoutProxy>();
        ((CheckoutProxy)config).Handler = (m, _) => m.Name == nameof(ISystemConfigService.GetIntAsync)
            ? Task.FromResult(24) : throw new NotSupportedException(m.Name);
        using var provider = new ServiceCollection()
            .AddSingleton<IBookingRepository>(new BookingRepository(db))
            .AddSingleton<IBookingWalletService>(wallet)
            .AddSingleton<IDisputeRepository>(new DisputeRepository(db))
            .AddSingleton<IAuditLogRepository>(new AuditLogRepository(db))
            .AddSingleton<MoveVN.Application.Common.Interfaces.IRedisLockService>(new MoveVN.Tests.FakeSettleLockService())
            .AddSingleton(contracts)
            .AddSingleton(DispatchProxy.Create<INotificationService, CheckoutReminderTests.NotificationProxy>())
            .BuildServiceProvider();
        var job = new BookingAutoCancelJob(new ConfigurationBuilder().Build(),
            NullLogger<BookingAutoCancelJob>.Instance, provider.GetRequiredService<IServiceScopeFactory>());
        await job.AutoCancelOverdueBookingsAsync(provider, config, default);
        db.ChangeTracker.Clear();
        var result = await db.Bookings.SingleAsync(b => b.Id == next.Id);
        result.Status.Should().Be("Cancelled");
        result.CancellationSource.Should().Be("PreviousBookingLateReturn");
        result.CancellationRefundAmount.Should().Be(held);
        result.CancellationForfeitedAmount.Should().Be(0m);
        (await db.Wallets.SingleAsync(w => w.UserId == CustomerId)).Balance.Should().Be(initialBalance + held);
    }

    [Fact]
    public async Task CompensatedLatePickup_NoShowAfterCompensationWindow_CancelsUnderNormalNoShowPolicy()
    {
        var (wallet, db) = CreateService(Guid.NewGuid().ToString());
        var next = await SeedDepositPaidBookingAsync(db, DateTime.UtcNow.AddHours(-25));
        var held = next.EscrowAmount;
        var initialBalance = (await db.Wallets.SingleAsync(w => w.UserId == CustomerId)).Balance;
        // Khách đã chấp nhận chờ, hệ thống đã bù giờ và cho cửa sổ check-in mới
        // (config GetIntAsync trả 24h) — cửa sổ đã hết, khách vẫn không đến.
        next.LatePickupAcceptedAt = DateTime.UtcNow.AddHours(-30);
        next.LatePickupCompensatedAt = DateTime.UtcNow.AddHours(-25);
        next.LatePickupCompensationHours = 2m;
        // Chuyến trước đã trả muộn (biên bản CheckOut muộn hơn giờ nhận của `next`):
        // nếu không có chốt "đã bù giờ" thì booking này sẽ được hoàn 100%.
        db.Bookings.Add(new Booking
        {
            Id = 998, VehicleId = next.VehicleId, Status = "Completed",
            StartDate = next.StartDate.AddDays(-2), EndDate = next.StartDate
        });
        db.InspectionReports.Add(new InspectionReport
        {
            BookingId = 998, Type = "CheckOut", ActualReturnAt = next.StartDate.AddHours(3)
        });
        await db.SaveChangesAsync();
        var contracts = DispatchProxy.Create<IContractService, CheckoutProxy>();
        ((CheckoutProxy)contracts).Handler = (m, _) => m.Name switch
        {
            nameof(IContractService.CancelLiveForBookingAsync) => Task.CompletedTask,
            nameof(IContractService.CancelPendingExtensionForBookingAsync) => Task.FromResult(false),
            _ => throw new NotSupportedException(m.Name),
        };
        var config = DispatchProxy.Create<ISystemConfigService, CheckoutProxy>();
        ((CheckoutProxy)config).Handler = (m, _) => m.Name == nameof(ISystemConfigService.GetIntAsync)
            ? Task.FromResult(24) : throw new NotSupportedException(m.Name);
        using var provider = new ServiceCollection()
            .AddSingleton<IBookingRepository>(new BookingRepository(db))
            .AddSingleton<IBookingWalletService>(wallet)
            .AddSingleton<IDisputeRepository>(new DisputeRepository(db))
            .AddSingleton<IAuditLogRepository>(new AuditLogRepository(db))
            .AddSingleton<MoveVN.Application.Common.Interfaces.IRedisLockService>(new MoveVN.Tests.FakeSettleLockService())
            .AddSingleton(contracts)
            .AddSingleton(DispatchProxy.Create<INotificationService, CheckoutReminderTests.NotificationProxy>())
            .BuildServiceProvider();
        var job = new BookingAutoCancelJob(new ConfigurationBuilder().Build(),
            NullLogger<BookingAutoCancelJob>.Instance, provider.GetRequiredService<IServiceScopeFactory>());
        await job.AutoCancelOverdueBookingsAsync(provider, config, default);
        db.ChangeTracker.Clear();
        var result = await db.Bookings.SingleAsync(b => b.Id == next.Id);
        result.Status.Should().Be("Cancelled");
        result.CancellationSource.Should().Be("OverdueNoShow");
        result.CancellationPolicyTier.Should().Be("LessThan3Days");
        result.CancellationRefundAmount.Should().Be(0m);
        result.CancellationForfeitedAmount.Should().Be(held);
        (await db.Wallets.SingleAsync(w => w.UserId == CustomerId)).Balance.Should().Be(initialBalance);
    }
    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public async Task PendingHandoverIssue_PreventsNoShowCancellation(bool revision)
    {
        var (wallet, db) = CreateService(Guid.NewGuid().ToString());
        var next = await SeedDepositPaidBookingAsync(db, DateTime.UtcNow.AddHours(-25));
        var held = next.EscrowAmount;
        var initialBalance = (await db.Wallets.SingleAsync(w => w.UserId == CustomerId)).Balance;
        if (revision) db.InspectionReports.Add(new InspectionReport { BookingId = next.Id, Type = "CheckIn", RequiresRevision = true });
        else db.SupportTickets.Add(new SupportTicket { BookingId = next.Id, UserId = CustomerId, Status = "Open" });
        await db.SaveChangesAsync();
        var contracts = DispatchProxy.Create<IContractService, CheckoutProxy>();
        ((CheckoutProxy)contracts).Handler = (m, _) => m.Name switch
        {
            nameof(IContractService.CancelLiveForBookingAsync) => Task.CompletedTask,
            // Không có gia hạn chờ ký trong kịch bản hủy tự động do trả muộn.
            nameof(IContractService.CancelPendingExtensionForBookingAsync) => Task.FromResult(false),
            _ => throw new NotSupportedException(m.Name),
        };
        var config = DispatchProxy.Create<ISystemConfigService, CheckoutProxy>();
        ((CheckoutProxy)config).Handler = (m, _) => m.Name == nameof(ISystemConfigService.GetIntAsync)
            ? Task.FromResult(24) : throw new NotSupportedException(m.Name);
        using var provider = new ServiceCollection()
            .AddSingleton<IBookingRepository>(new BookingRepository(db))
            .AddSingleton<IBookingWalletService>(wallet)
            .AddSingleton<IDisputeRepository>(new DisputeRepository(db))
            .AddSingleton<IAuditLogRepository>(new AuditLogRepository(db))
            .AddSingleton<MoveVN.Application.Common.Interfaces.IRedisLockService>(new MoveVN.Tests.FakeSettleLockService())
            .AddSingleton(contracts)
            .AddSingleton(DispatchProxy.Create<INotificationService, CheckoutReminderTests.NotificationProxy>())
            .BuildServiceProvider();
        var job = new BookingAutoCancelJob(new ConfigurationBuilder().Build(),
            NullLogger<BookingAutoCancelJob>.Instance, provider.GetRequiredService<IServiceScopeFactory>());
        await job.AutoCancelOverdueBookingsAsync(provider, config, default);
        db.ChangeTracker.Clear();
        var result = await db.Bookings.SingleAsync(b => b.Id == next.Id);
        result.Status.Should().Be("DepositPaid");
        result.CancellationSource.Should().BeNull();
        (await db.Wallets.SingleAsync(w => w.UserId == CustomerId)).Balance.Should().Be(initialBalance);
    }
}
