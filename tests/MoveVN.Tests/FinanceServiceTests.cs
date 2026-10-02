using FluentAssertions;
using Microsoft.EntityFrameworkCore;
using MoveVN.Application.Modules.Finance.Services;
using MoveVN.Domain.Entities;
using MoveVN.Domain.Enums;
using MoveVN.Infrastructure.Persistence;
using MoveVN.Infrastructure.Persistence.Repositories;
using MoveVN.Infrastructure.Persistence.Repositories.Bookings;
using Xunit;

namespace MoveVN.Tests;

public class FinanceServiceTests
{
    private static AppDbContext CreateContext()
    {
        var options = new DbContextOptionsBuilder<AppDbContext>()
            .UseInMemoryDatabase(Guid.NewGuid().ToString())
            .Options;
        return new AppDbContext(options);
    }

    private static FinanceService CreateService(AppDbContext context)
        => new(new WalletRepository(context), new WithdrawalRepository(context), new BookingRepository(context));

    private static async Task SeedAsync(AppDbContext context)
    {
        var wallet = new Wallet { UserId = 11, Balance = 1_000_000m, TotalEarned = 1_200_000m, TotalSpent = 200_000m };
        context.Wallets.Add(wallet);
        await context.SaveChangesAsync();

        var now = DateTime.UtcNow;
        context.WalletTransactions.AddRange(
            new WalletTransaction
            {
                WalletId = wallet.Id, Type = WalletTransactionType.PlatformFeeRevenue,
                Amount = 100_000m, BalanceAfter = 100_000m,
                IdempotencyKey = "fee-1", Status = "Completed", CreatedAt = now.AddDays(-2),
            },
            new WalletTransaction
            {
                WalletId = wallet.Id, Type = WalletTransactionType.PlatformFeeRevenue,
                Amount = 50_000m, BalanceAfter = 150_000m,
                IdempotencyKey = "fee-2", Status = "Completed", CreatedAt = now.AddDays(-1),
            },
            new WalletTransaction
            {
                WalletId = wallet.Id, Type = WalletTransactionType.PlatformFeeRevenue,
                Amount = 999_000m, BalanceAfter = 999_000m,
                IdempotencyKey = "fee-pending", Status = "Pending", CreatedAt = now,
            },
            new WalletTransaction
            {
                WalletId = wallet.Id, Type = WalletTransactionType.TopUp,
                Amount = 500_000m, BalanceAfter = 650_000m,
                IdempotencyKey = "topup-1", Status = "Completed", CreatedAt = now.AddDays(-1),
            });

        context.Bookings.AddRange(
            new Booking
            {
                BookingCode = "BK-HELD-1", CustomerId = 21, VehicleId = 31, OwnerId = 41,
                StartDate = now.AddDays(-5), EndDate = now.AddDays(-2), TotalDays = 3,
                BasePrice = 1_000_000m, PlatformFee = 100_000m, DepositAmount = 200_000m,
                TotalAmount = 1_000_000m, EscrowAmount = 200_000m, EscrowStatus = "Held",
                PickupAddress = "A", ReturnAddress = "A", Status = "InProgress",
                PlatformFeeType = "Percent", PlatformFeeValue = 10m,
            },
            new Booking
            {
                BookingCode = "BK-HELD-2", CustomerId = 22, VehicleId = 31, OwnerId = 41,
                StartDate = now.AddDays(-4), EndDate = now.AddDays(-1), TotalDays = 3,
                BasePrice = 2_000_000m, PlatformFee = 200_000m, DepositAmount = 400_000m,
                TotalAmount = 2_000_000m, EscrowAmount = 300_000m, EscrowStatus = "Held",
                PickupAddress = "B", ReturnAddress = "B", Status = "InProgress",
                PlatformFeeType = "Percent", PlatformFeeValue = 10m,
            },
            new Booking
            {
                BookingCode = "BK-DONE", CustomerId = 23, VehicleId = 31, OwnerId = 41,
                StartDate = now.AddDays(-10), EndDate = now.AddDays(-8), TotalDays = 2,
                BasePrice = 500_000m, PlatformFee = 50_000m, DepositAmount = 100_000m,
                TotalAmount = 500_000m, EscrowAmount = 0m, EscrowStatus = "Settled",
                PickupAddress = "C", ReturnAddress = "C", Status = "Completed",
                PlatformFeeType = "Percent", PlatformFeeValue = 10m,
            });

        context.WithdrawalRequests.AddRange(
            new WithdrawalRequest
            {
                UserId = 41, Amount = 400_000m,
                BankAccountNumber = "123", BankName = "VCB", BankAccountHolderName = "Owner",
                Status = "Completed", ProcessedAt = now.AddDays(-1), CreatedAt = now.AddDays(-2),
            },
            new WithdrawalRequest
            {
                UserId = 42, Amount = 700_000m,
                BankAccountNumber = "456", BankName = "TCB", BankAccountHolderName = "Owner2",
                Status = "Pending", CreatedAt = now,
            });

        await context.SaveChangesAsync();
    }

    [Fact]
    public async Task GetOverviewAsync_SumsRevenueHeldPayoutAndTransactions()
    {
        using var context = CreateContext();
        await SeedAsync(context);
        var service = CreateService(context);

        var overview = await service.GetOverviewAsync();

        overview.SystemRevenue.Should().Be(150_000m);
        overview.HeldAmount.Should().Be(500_000m);
        overview.HeldCount.Should().Be(2);
        overview.PaidOutAmount.Should().Be(400_000m);
        // Completed txs: 100k + 50k + 500k (pending fee excluded).
        overview.TransactionCount.Should().Be(3);
        overview.TransactionVolume.Should().Be(650_000m);
    }

    [Fact]
    public async Task GetRevenueReportAsync_DayBucketsFillGapsAndTotals()
    {
        using var context = CreateContext();
        await SeedAsync(context);
        var service = CreateService(context);

        var to = DateTime.UtcNow.Date;
        var report = await service.GetRevenueReportAsync(to.AddDays(-3), to, "day");

        report.Granularity.Should().Be("day");
        report.Points.Should().HaveCount(4);
        report.Points.Select(p => p.PlatformFeeRevenue).Should().BeEquivalentTo([0m, 100_000m, 50_000m, 0m]);
        report.Points.Select(p => p.WithdrawalsPaid).Should().BeEquivalentTo([0m, 0m, 400_000m, 0m]);
        report.TotalPlatformFeeRevenue.Should().Be(150_000m);
        report.TotalWithdrawalsPaid.Should().Be(400_000m);
    }

    [Fact]
    public async Task GetRevenueReportAsync_WeekBucketsGroupByMonday()
    {
        using var context = CreateContext();
        await SeedAsync(context);
        var service = CreateService(context);

        var to = DateTime.UtcNow.Date;
        var report = await service.GetRevenueReportAsync(to.AddDays(-13), to, "week");

        report.Granularity.Should().Be("week");
        report.Points.Should().NotBeEmpty();
        report.TotalPlatformFeeRevenue.Should().Be(150_000m);
        report.TotalWithdrawalsPaid.Should().Be(400_000m);
    }

    [Fact]
    public async Task GetRevenueReportAsync_InvalidGranularityDefaultsToDay()
    {
        using var context = CreateContext();
        await SeedAsync(context);
        var service = CreateService(context);

        var to = DateTime.UtcNow.Date;
        var report = await service.GetRevenueReportAsync(to.AddDays(-1), to, "fortnight");

        report.Granularity.Should().Be("day");
        report.Points.Should().HaveCount(2);
    }
}
