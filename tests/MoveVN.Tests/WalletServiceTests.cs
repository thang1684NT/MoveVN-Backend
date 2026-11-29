using FluentAssertions;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Diagnostics;
using MoveVN.Application.Modules.Wallets.DTOs;
using MoveVN.Application.Modules.Wallets.Services;
using MoveVN.Domain.Entities;
using MoveVN.Infrastructure.Persistence;
using MoveVN.Infrastructure.Persistence.Repositories;

namespace MoveVN.Tests;

public class WalletServiceTests
{
    private static async Task<(WalletService Service, AppDbContext Db)> CreateAsync()
    {
        var options = new DbContextOptionsBuilder<AppDbContext>()
            .UseInMemoryDatabase(Guid.NewGuid().ToString())
            .ConfigureWarnings(x => x.Ignore(InMemoryEventId.TransactionIgnoredWarning)).Options;
        var db = new AppDbContext(options);
        db.Wallets.AddRange(new Wallet { Id = 7, UserId = 1 }, new Wallet { Id = 8, UserId = 2 });
        db.WalletTransactions.AddRange(
            new WalletTransaction { Id = 1, WalletId = 7, Type = "TopUp", Amount = 100_000m, CreatedAt = DateTime.UtcNow.AddMinutes(-4) },
            new WalletTransaction { Id = 2, WalletId = 7, Type = "Penalty", Amount = -20_000m, CreatedAt = DateTime.UtcNow.AddMinutes(-3) },
            new WalletTransaction { Id = 3, WalletId = 7, Type = "Refund", Amount = 30_000m, CreatedAt = DateTime.UtcNow.AddMinutes(-2) },
            new WalletTransaction { Id = 4, WalletId = 7, Type = "AdminAdjust", Amount = 0m, CreatedAt = DateTime.UtcNow.AddMinutes(-1) },
            new WalletTransaction { Id = 5, WalletId = 8, Type = "TopUp", Amount = 50_000m });
        await db.SaveChangesAsync();
        return (new WalletService(new WalletRepository(db), new UnitOfWork(db)), db);
    }

    [Theory]
    [InlineData(null, 4)]
    [InlineData("credit", 2)]
    [InlineData("debit", 1)]
    public async Task GetMyTransactionsAsync_FiltersByAmountDirection(string? direction, int expectedCount)
    {
        var (service, db) = await CreateAsync();
        await using (db)
        {
            var (items, totalCount) = await service.GetMyTransactionsAsync(1, new WalletTransactionListRequest(Direction: direction));

            totalCount.Should().Be(expectedCount);
            items.Should().HaveCount(expectedCount);
            if (direction == "credit") items.Should().OnlyContain(x => x.Amount > 0m);
            if (direction == "debit") items.Should().OnlyContain(x => x.Amount < 0m);
        }
    }

    [Fact]
    public async Task GetMyTransactionsAsync_DirectionFilterKeepsPaginationTotal()
    {
        var (service, db) = await CreateAsync();
        await using (db)
        {
            var firstPage = await service.GetMyTransactionsAsync(1,
                new WalletTransactionListRequest(Page: 1, PageSize: 1, Direction: "credit"));
            var secondPage = await service.GetMyTransactionsAsync(1,
                new WalletTransactionListRequest(Page: 2, PageSize: 1, Direction: "credit"));

            firstPage.TotalCount.Should().Be(2);
            secondPage.TotalCount.Should().Be(2);
            firstPage.Items.Should().ContainSingle().Which.Amount.Should().Be(30_000m);
            secondPage.Items.Should().ContainSingle().Which.Amount.Should().Be(100_000m);
        }
    }
}
