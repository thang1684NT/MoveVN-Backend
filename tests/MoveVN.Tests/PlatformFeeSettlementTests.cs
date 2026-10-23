using FluentAssertions;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Diagnostics;
using Microsoft.Extensions.Logging.Abstractions;
using MoveVN.Application.Modules.Bookings.Interfaces;
using MoveVN.Application.Modules.Bookings.Services;
using MoveVN.Application.Modules.Payments.Interfaces;
using MoveVN.Application.Modules.Payments.Services;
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
    private static (BookingWalletService Service, PlatformWalletService PlatformWallet, AppDbContext Ctx) CreateServiceWithPlatformWallet(string dbName)
    {
        var options = new DbContextOptionsBuilder<AppDbContext>()
            .UseInMemoryDatabase(dbName)
            .ConfigureWarnings(w => w.Ignore(InMemoryEventId.TransactionIgnoredWarning))
            .Options;
        var ctx = new AppDbContext(options);
        var disputeRepo = new DisputeRepository(ctx);
        var platformWallet = new PlatformWalletService(
            new WalletRepository(ctx), disputeRepo,
            NullLogger<PlatformWalletService>.Instance, new NoopAuditLogService());
        var service = new BookingWalletService(
            new WalletRepository(ctx),
            new PaymentRepository(ctx),
            disputeRepo,
            new ThrowingUserRepository(),
            new ThrowingPayOsService(),
            new BookingRepository(ctx),
            platformWallet,
            new FakeSettleLockService(),
            NullLogger<BookingWalletService>.Instance,
            new NoopAuditLogService());
        return (service, platformWallet, ctx);
    }

    [Fact]
    public async Task CancellationSettlement_WithPaidDepositForfeit_WritesUserMoneyEvenWhenPlatformWalletUnconfigured()
    {
        // 2 Admin + không cấu hình ví nền tảng: đúng case booking 78 — phí nền tảng KHÔNG được
        // kéo sập việc hoàn cọc / bồi hoàn chủ xe.
        var (service, _, ctx) = CreateServiceWithPlatformWallet("wallet-cancel-fee-config-broken");
        var now = DateTime.UtcNow;
        var booking = await SeedDepositPaidBookingAsync(ctx, now.AddDays(-1));
        ctx.Roles.Add(new Role { Id = 1, Name = "Admin" });
        ctx.UserRoles.AddRange(
            new UserRole { UserId = 11, RoleId = 1 },
            new UserRole { UserId = 22, RoleId = 1 });
        await ctx.SaveChangesAsync();

        // 0% refund => toàn bộ cọc bị khấu trừ: chủ xe nhận 90%, sàn giữ 10%.
        var quote = service.BuildCancellationQuote(booking, 500_000m, now.AddDays(10));
        quote.CanCancel.Should().BeFalse();
        var forfeitQuote = new MoveVN.Application.Modules.Bookings.DTOs.BookingCancellationQuote
        {
            BookingId = booking.Id,
            CanCancel = true,
            HasPaidDeposit = true,
            PaidDepositAmount = 500_000m,
            RefundPercent = 0,
            RefundAmount = 0m,
            ForfeitedAmount = 500_000m,
            PolicyMessage = "test",
        };

        await service.ApplyCancellationWalletSettlementAsync(booking, forfeitQuote, now, default, "OverdueNoShow");
        await ctx.SaveChangesAsync();

        // Tiền người dùng phải được ghi nhận dù ví nền tảng chưa cấu hình.
        var ownerWallet = ctx.Wallets.Single(w => w.UserId == OwnerId);
        ownerWallet.Balance.Should().Be(450_000m);
        ctx.WalletTransactions.Count(t => t.Type == WalletTransactionType.BookingEarning).Should().Be(1);
        ctx.WalletTransactions.Should().NotContain(t => t.Type == WalletTransactionType.PlatformFeeRevenue);
        booking.CancellationPlatformFee.Should().Be(50_000m);
        booking.EscrowStatus.Should().Be("Forfeited");

        // Thu phí nền tảng phải THẤT BẠI MỀM (không ném), vì ví nền tảng trỏ sai/không cấu hình.
        var settled = await service.TrySettlePlatformFeeAsync(booking, now, default);
        settled.Should().BeFalse();
        ctx.WalletTransactions.Should().NotContain(t => t.Type == WalletTransactionType.PlatformFeeRevenue);
        // Số dư chủ xe không bị đụng tới.
        ctx.Wallets.Single(w => w.UserId == OwnerId).Balance.Should().Be(450_000m);
    }

    [Fact]
    public async Task PendingPlatformFeeSweep_CollectsFeeOnceConfigIsFixed()
    {
        var (service, _, ctx) = CreateServiceWithPlatformWallet("wallet-cancel-fee-sweep");
        var now = DateTime.UtcNow;
        var booking = await SeedDepositPaidBookingAsync(ctx, now.AddDays(-1));
        // 1 Admin duy nhất: ví nền tảng fallback hợp lệ.
        ctx.Roles.Add(new Role { Id = 1, Name = "Admin" });
        ctx.UserRoles.Add(new UserRole { UserId = 11, RoleId = 1 });
        await ctx.SaveChangesAsync();

        var forfeitQuote = new MoveVN.Application.Modules.Bookings.DTOs.BookingCancellationQuote
        {
            BookingId = booking.Id,
            CanCancel = true,
            HasPaidDeposit = true,
            PaidDepositAmount = 500_000m,
            RefundPercent = 0,
            RefundAmount = 0m,
            ForfeitedAmount = 500_000m,
            PolicyMessage = "test",
        };
        await service.ApplyCancellationWalletSettlementAsync(booking, forfeitQuote, now, default, "OverdueNoShow");
        await ctx.SaveChangesAsync();

        // Chưa thu phí: sweep phải tìm thấy và thu đúng một lần.
        var collected = await service.CollectPendingPlatformFeesAsync(50);
        collected.Should().Be(1);
        var feeTx = ctx.WalletTransactions.Single(t => t.Type == WalletTransactionType.PlatformFeeRevenue);
        feeTx.Amount.Should().Be(50_000m);
        feeTx.IdempotencyKey.Should().Be($"booking_cancel_platform_fee_{booking.Id}");

        // Lần sweep sau không thu lại (idempotent).
        (await service.CollectPendingPlatformFeesAsync(50)).Should().Be(0);
        ctx.WalletTransactions.Count(t => t.Type == WalletTransactionType.PlatformFeeRevenue).Should().Be(1);
    }

    [Fact]
    public async Task PendingPlatformFeeSweep_IgnoresAlreadyCollectedCompletionFee()
    {
        var (service, _, ctx) = CreateServiceWithPlatformWallet("wallet-completion-fee-sweep");
        var now = DateTime.UtcNow;
        var booking = await SeedDepositPaidBookingAsync(ctx, now.AddDays(-5));
        booking.Status = "Completed";
        booking.EscrowStatus = "Released";
        booking.EscrowSettledAt = now;
        ctx.Roles.Add(new Role { Id = 1, Name = "Admin" });
        ctx.UserRoles.Add(new UserRole { UserId = 11, RoleId = 1 });
        await ctx.SaveChangesAsync();

        var collected = await service.CollectPendingPlatformFeesAsync(50);
        collected.Should().Be(1);
        ctx.WalletTransactions.Single(t => t.Type == WalletTransactionType.PlatformFeeRevenue)
            .IdempotencyKey.Should().Be($"booking_platform_fee_{booking.Id}");
        (await service.CollectPendingPlatformFeesAsync(50)).Should().Be(0);
    }
}
