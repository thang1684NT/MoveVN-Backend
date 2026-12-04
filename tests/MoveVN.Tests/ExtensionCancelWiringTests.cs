using System.Reflection;
using FluentAssertions;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Logging.Abstractions;
using MoveVN.Application.Modules.Bookings.DTOs;
using MoveVN.Application.Modules.Bookings.Interfaces;
using MoveVN.Application.Modules.Bookings.Services;
using MoveVN.Application.Modules.Contracts.Interfaces;
using MoveVN.Application.Modules.DynamicPricing.Interfaces;
using MoveVN.Application.Modules.Notifications.Interfaces;
using MoveVN.Domain.Entities;
using MoveVN.Domain.Enums;
using MoveVN.Infrastructure.Persistence;
using MoveVN.Infrastructure.Persistence.Repositories;
using MoveVN.Infrastructure.Persistence.Repositories.Bookings;
using MoveVN.Infrastructure.Persistence.Repositories.Disputes;
using Xunit;

namespace MoveVN.Tests;

public partial class BookingWalletServiceTests
{
    private class CancelContractProxy : DispatchProxy
    {
        public Func<MethodInfo, object?[]?, object?> Handler { get; set; } = null!;
        protected override object? Invoke(MethodInfo? method, object?[]? args) => Handler(method!, args);
    }

    private sealed class RiskScorer : IBookingRiskScorer
    {
        public BookingRiskResult Calculate(BookingRiskContext context)
            => new() { Score = 0, Level = "Low", Factors = [] };
    }

    private static IDynamicPricingService CreateCancellationPricing()
    {
        var pricing = DispatchProxy.Create<IDynamicPricingService, CancelContractProxy>();
        ((CancelContractProxy)pricing).Handler = (method, _) => method.Name == nameof(IDynamicPricingService.InvalidateAsync)
            ? Task.CompletedTask : throw new NotSupportedException(method.Name);
        return pricing;
    }

    private static BookingService CreateCancelBookingService(
        AppDbContext db,
        IBookingWalletService wallet,
        IContractService contracts)
        => new(
            new BookingRepository(db),
            null!,
            new UserRepository(db, null!),
            new RiskScorer(),
            DispatchProxy.Create<INotificationService, CheckoutReminderTests.NotificationProxy>(),
            new FakeSettleLockService(),
            null!,
            wallet,
            new DisputeRepository(db),
            null!,
            new VehicleCatalogRepository(db),
            null!,
            null!,
            NullLogger<BookingService>.Instance,
            CreateCancellationPricing(),
            contracts,
            new AuditLogRepository(db),
            new NoopAuditLogService());

    [Fact]
    public async Task CustomerCancel_WithPendingExtensionTopUp_RestoresBeforeQuote_SoTopUpIsNotForfeited()
    {
        var (walletService, db) = CreateService(Guid.NewGuid().ToString());
        var booking = await SeedDepositPaidBookingAsync(db, DateTime.UtcNow.AddDays(5));
        // Cọc bổ sung gia hạn đã thu qua ví: escrow tăng lên 600k trong khi gia hạn vẫn chờ ký.
        db.Payments.Add(new Payment
        {
            BookingId = booking.Id,
            PayerId = CustomerId,
            Type = "BookingDepositTopUp",
            Amount = 100_000m,
            Gateway = "Wallet",
            Status = PaymentStatus.Paid,
            ContractVersion = "1.1",
            CreatedAt = DateTime.UtcNow,
        });
        booking.EscrowAmount = 600_000m;
        await db.SaveChangesAsync();

        var restoreCalls = 0;
        var contracts = DispatchProxy.Create<IContractService, CancelContractProxy>();
        ((CancelContractProxy)contracts).Handler = (m, args) =>
        {
            if (m!.Name == nameof(IContractService.CancelLiveForBookingAsync))
                return Task.CompletedTask;
            if (m.Name == nameof(IContractService.CancelPendingExtensionForBookingAsync))
            {
                restoreCalls++;
                // Mô phỏng hiệu ứng của CancelPendingExtensionAsync: hoàn 100% cọc bổ sung và giảm escrow.
                var reloaded = db.Bookings.First(b => b.Id == (long)args![0]!);
                var topUps = db.Payments
                    .Where(p => p.BookingId == reloaded.Id && p.Type == "BookingDepositTopUp" && p.Status == PaymentStatus.Paid)
                    .ToList();
                var refunded = topUps.Sum(p => p.Amount);
                foreach (var payment in topUps)
                {
                    payment.Status = PaymentStatus.Refunded;
                    payment.RefundedAmount = payment.Amount;
                    payment.RefundedAt = DateTime.UtcNow;
                }
                db.Wallets.First(w => w.UserId == reloaded.CustomerId).Balance += refunded;
                reloaded.EscrowAmount = Math.Max(reloaded.EscrowAmount - refunded, 0m);
                db.SaveChanges();
                return Task.FromResult(true);
            }
            throw new NotSupportedException(m.Name);
        };
        var service = CreateCancelBookingService(db, walletService, contracts);

        var result = await service.CancelByCustomerAsync(booking.Id, CustomerId, new CancelBookingRequest { Reason = "Đổi kế hoạch" });

        restoreCalls.Should().Be(1);
        result.Status.Should().Be("Cancelled");
        db.ChangeTracker.Clear();
        var reloaded = await db.Bookings.AsNoTracking().SingleAsync(b => b.Id == booking.Id);
        // 50% của 500k cọc gốc — quote được tính SAU khi restore, không khấu trừ 100k cọc bổ sung.
        reloaded.CancellationRefundAmount.Should().Be(250_000m);
        reloaded.CancellationForfeitedAmount.Should().Be(250_000m);
        reloaded.EscrowStatus.Should().Be("PartiallyForfeited");
        // 100k seed + 100k hoàn cọc bổ sung + 250k hoàn cọc gốc.
        (await db.Wallets.AsNoTracking().SingleAsync(w => w.UserId == CustomerId)).Balance.Should().Be(450_000m);
        var topUp = await db.Payments.AsNoTracking().SingleAsync(p => p.Type == "BookingDepositTopUp");
        topUp.Status.Should().Be("Refunded");
        topUp.RefundedAmount.Should().Be(100_000m);
    }

    [Fact]
    public async Task CustomerCancel_WithoutPendingExtension_ProceedsWithNormalPolicy()
    {
        var (walletService, db) = CreateService(Guid.NewGuid().ToString());
        var booking = await SeedDepositPaidBookingAsync(db, DateTime.UtcNow.AddDays(5));

        var restoreCalls = 0;
        var contracts = DispatchProxy.Create<IContractService, CancelContractProxy>();
        ((CancelContractProxy)contracts).Handler = (m, _) =>
        {
            if (m!.Name == nameof(IContractService.CancelLiveForBookingAsync))
                return Task.CompletedTask;
            if (m.Name == nameof(IContractService.CancelPendingExtensionForBookingAsync))
            {
                restoreCalls++;
                return Task.FromResult(false);
            }
            throw new NotSupportedException(m.Name);
        };
        var service = CreateCancelBookingService(db, walletService, contracts);

        var result = await service.CancelByCustomerAsync(booking.Id, CustomerId, new CancelBookingRequest { Reason = "Đổi kế hoạch" });

        restoreCalls.Should().Be(1);
        result.Status.Should().Be("Cancelled");
        db.ChangeTracker.Clear();
        var reloaded = await db.Bookings.AsNoTracking().SingleAsync(b => b.Id == booking.Id);
        reloaded.CancellationRefundAmount.Should().Be(250_000m);
        reloaded.CancellationForfeitedAmount.Should().Be(250_000m);
    }
}
