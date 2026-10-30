using FluentAssertions;
using Microsoft.EntityFrameworkCore;
using MoveVN.Application.Modules.Finance.DTOs;
using MoveVN.Application.Modules.Finance.Services;
using MoveVN.Application.Modules.Payments.Services;
using MoveVN.Application.Modules.SystemConfigs.DTOs;
using MoveVN.Application.Modules.SystemConfigs.Interfaces;
using MoveVN.Domain.Entities;
using MoveVN.Infrastructure.Persistence;
using MoveVN.Infrastructure.Persistence.Repositories;
using Xunit;

namespace MoveVN.Tests;

/// <summary>
/// L4: cảnh báo tài chính read-only cho admin/staff — ví nền tảng chưa cấu hình và cọc bị kẹt.
/// Không tự chuyển tiền; chỉ đánh dấu để đối soát tay.
/// </summary>
public class FinanceAlertsTests
{
    private sealed class StubPlatformWalletService : IPlatformWalletService
    {
        public long? UserId { get; set; }
        public Task<long?> TryGetPlatformWalletUserIdAsync(CancellationToken ct = default) => Task.FromResult(UserId);
        public Task<long> GetPlatformWalletUserIdAsync(CancellationToken ct = default)
            => UserId is null ? throw new InvalidOperationException() : Task.FromResult(UserId.Value);
        public Task<Wallet> GetOrCreatePlatformWalletAsync(DateTime now, CancellationToken ct = default) => throw new NotSupportedException();
        public Task<Wallet?> TryGetOrCreatePlatformWalletAsync(DateTime now, CancellationToken ct = default) => throw new NotSupportedException();
    }

    private sealed class StubSystemConfigService : ISystemConfigService
    {
        public int ReturningStuckHours { get; set; } = 24;
        public Task<int> GetIntAsync(string key, int fallback, CancellationToken cancellationToken = default)
            => Task.FromResult(key == SystemConfigKeys.ReturningStuckHours ? ReturningStuckHours : fallback);
        public Task<IReadOnlyList<SystemConfigResponse>> GetAllAsync(CancellationToken cancellationToken = default) => throw new NotSupportedException();
        public Task<IReadOnlyList<SystemConfigResponse>> UpdateAsync(UpdateSystemConfigRequest request, long? updatedBy, CancellationToken cancellationToken = default) => throw new NotSupportedException();
        public Task<string> GetStringAsync(string key, string fallback, CancellationToken cancellationToken = default) => Task.FromResult(fallback);
        public Task<decimal> GetDecimalAsync(string key, decimal fallback, CancellationToken cancellationToken = default) => Task.FromResult(fallback);
        public Task<bool> GetBoolAsync(string key, bool fallback, CancellationToken cancellationToken = default) => Task.FromResult(fallback);
    }

    private static AppDbContext CreateContext()
        => new(new DbContextOptionsBuilder<AppDbContext>().UseInMemoryDatabase(Guid.NewGuid().ToString()).Options);

    private static FinanceService CreateService(AppDbContext db, long? platformUserId, int returningStuckHours = 24)
        => new(new FinanceReadRepository(db), new StubPlatformWalletService { UserId = platformUserId }, new StubSystemConfigService { ReturningStuckHours = returningStuckHours });

    [Fact]
    public async Task Alerts_UnconfiguredPlatformWallet_AndStuckDeposits_AreReported()
    {
        using var db = CreateContext();
        var now = DateTime.UtcNow;

        db.Bookings.AddRange(
            new Booking { Id = 1, BookingCode = "BK-C1", Status = "Completed", EscrowStatus = "Held", EscrowAmount = 300_000m, CompletedAt = now.AddHours(-72), StartDate = now.AddDays(-5), EndDate = now.AddDays(-2), CreatedAt = now.AddDays(-6), UpdatedAt = now.AddDays(-2) },
            new Booking { Id = 2, BookingCode = "BK-I1", Status = "InProgress", EscrowStatus = "Held", EscrowAmount = 250_000m, StartDate = now.AddDays(-5), EndDate = now.AddHours(-3), CreatedAt = now.AddDays(-6), UpdatedAt = now.AddHours(-3) },
            new Booking { Id = 3, BookingCode = "BK-R1", Status = "Returning", EscrowStatus = "Held", EscrowAmount = 180_000m, StartDate = now.AddDays(-5), EndDate = now.AddDays(-1), CreatedAt = now.AddDays(-6), UpdatedAt = now.AddHours(-30) });
        await db.SaveChangesAsync();

        var service = CreateService(db, platformUserId: null);
        var alerts = await service.GetAlertsAsync();

        alerts.PlatformWalletConfigured.Should().BeFalse();
        alerts.CompletedMissingCheckoutCount.Should().Be(1);
        alerts.CompletedMissingCheckoutAmount.Should().Be(300_000m);
        alerts.InProgressOverdueCount.Should().Be(1);
        alerts.ReturningStuckCount.Should().Be(1);
        alerts.Messages.Should().NotBeEmpty();
    }

    [Fact]
    public async Task Alerts_ConfiguredWallet_NoIssues_ReturnsEmptyMessages()
    {
        using var db = CreateContext();
        db.Bookings.Add(new Booking { Id = 1, BookingCode = "BK-OK", Status = "InProgress", EscrowStatus = "Held", EscrowAmount = 100_000m, StartDate = DateTime.UtcNow.AddDays(-1), EndDate = DateTime.UtcNow.AddDays(2), CreatedAt = DateTime.UtcNow.AddDays(-2), UpdatedAt = DateTime.UtcNow.AddDays(-1) });
        await db.SaveChangesAsync();

        var service = CreateService(db, platformUserId: 5);
        var alerts = await service.GetAlertsAsync();

        alerts.PlatformWalletConfigured.Should().BeTrue();
        alerts.InProgressOverdueCount.Should().Be(0);
        alerts.ReturningStuckCount.Should().Be(0);
        alerts.CompletedMissingCheckoutCount.Should().Be(0);
        alerts.Messages.Should().BeEmpty();
    }
}
