using System.Reflection;
using FluentAssertions;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging.Abstractions;
using MoveVN.Api.Services;
using MoveVN.Application.Common.Interfaces;
using MoveVN.Application.Interfaces;
using MoveVN.Application.Modules.Bookings.Interfaces;
using MoveVN.Application.Modules.Contracts.Interfaces;
using MoveVN.Application.Modules.Disputes.Interfaces;
using MoveVN.Application.Modules.Notifications.Interfaces;
using MoveVN.Application.Modules.SystemConfigs.Interfaces;
using MoveVN.Infrastructure.Persistence.Repositories;
using MoveVN.Infrastructure.Persistence.Repositories.Bookings;
using MoveVN.Infrastructure.Persistence.Repositories.Disputes;
using Xunit;

namespace MoveVN.Tests;

public partial class BookingWalletServiceTests
{
    private sealed class BlockingLockService : IRedisLockService
    {
        public int Attempts { get; private set; }
        public Task<RedisLock?> AcquireLockAsync(string lockKey, TimeSpan expiry, CancellationToken cancellationToken = default)
        {
            Attempts++;
            return Task.FromResult<RedisLock?>(null); // Mô phỏng luồng khác đang giữ khóa.
        }
        public Task ReleaseLockAsync(RedisLock lockObj, CancellationToken cancellationToken = default) => Task.CompletedTask;
    }

    [Fact]
    public async Task AutoCancelOverdue_WhenLockHeldByOtherFlow_LeavesBookingUntouched()
    {
        var (wallet, db) = CreateService(Guid.NewGuid().ToString());
        var next = await SeedDepositPaidBookingAsync(db, DateTime.UtcNow.AddHours(-25));
        var originalStatus = next.Status;
        var originalEscrow = next.EscrowStatus;

        var contracts = DispatchProxy.Create<IContractService, CheckoutProxy>();
        ((CheckoutProxy)contracts).Handler = (m, _) => m.Name == nameof(IContractService.CancelLiveForBookingAsync)
            ? Task.CompletedTask : throw new NotSupportedException(m.Name);
        var config = DispatchProxy.Create<ISystemConfigService, CheckoutProxy>();
        ((CheckoutProxy)config).Handler = (m, _) => m.Name == nameof(ISystemConfigService.GetIntAsync)
            ? Task.FromResult(24) : throw new NotSupportedException(m.Name);
        var blockingLock = new BlockingLockService();
        using var provider = new ServiceCollection()
            .AddSingleton<IBookingRepository>(new BookingRepository(db))
            .AddSingleton<IBookingWalletService>(wallet)
            .AddSingleton<IDisputeRepository>(new DisputeRepository(db))
            .AddSingleton<IAuditLogRepository>(new AuditLogRepository(db))
            .AddSingleton<IRedisLockService>(blockingLock)
            .AddSingleton(contracts)
            .AddSingleton(DispatchProxy.Create<INotificationService, CheckoutReminderTests.NotificationProxy>())
            .BuildServiceProvider();
        var job = new BookingAutoCancelJob(new ConfigurationBuilder().Build(),
            NullLogger<BookingAutoCancelJob>.Instance, provider.GetRequiredService<IServiceScopeFactory>());

        await job.AutoCancelOverdueBookingsAsync(provider, config, default);

        blockingLock.Attempts.Should().BeGreaterThan(0);
        db.ChangeTracker.Clear();
        var result = await db.Bookings.SingleAsync(b => b.Id == next.Id);
        result.Status.Should().Be(originalStatus);
        result.EscrowStatus.Should().Be(originalEscrow);
        result.CancellationSource.Should().BeNull();
        (await db.WalletTransactions.CountAsync()).Should().Be(0);
    }
}
