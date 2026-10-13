using FluentAssertions;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Diagnostics;
using MoveVN.Application.Common.Exceptions;
using MoveVN.Application.Modules.Wallets.Services;
using MoveVN.Domain.Entities;
using MoveVN.Infrastructure.Persistence;
using MoveVN.Infrastructure.Persistence.Repositories;

namespace MoveVN.Tests;

public class AdminWalletServiceTests
{
    [Fact]
    public async Task AdjustBalance_RetryWithSameRequestId_AppliesExactlyOnce()
    {
        var options = new DbContextOptionsBuilder<AppDbContext>()
            .UseInMemoryDatabase(Guid.NewGuid().ToString())
            .ConfigureWarnings(x => x.Ignore(InMemoryEventId.TransactionIgnoredWarning)).Options;
        await using var db = new AppDbContext(options);
        db.Wallets.Add(new Wallet { UserId = 10, Balance = 100_000m });
        await db.SaveChangesAsync();
        var service = new AdminWalletService(new WalletRepository(db), new FakeWithdrawalUserRepository(),
            new UnitOfWork(db), new NoopAuditLogService());
        var requestId = Guid.NewGuid().ToString();

        await service.AdjustBalanceAsync(10, 50_000m, "Đối soát", requestId, 99);
        var retry = await service.AdjustBalanceAsync(10, 50_000m, "Đối soát", requestId, 99);

        retry.Balance.Should().Be(150_000m);
        db.WalletTransactions.Should().ContainSingle(t => t.Type == "AdminAdjust");
    }

    [Fact]
    public async Task AdjustBalance_ReusedRequestIdWithDifferentPayload_IsRejected()
    {
        var options = new DbContextOptionsBuilder<AppDbContext>()
            .UseInMemoryDatabase(Guid.NewGuid().ToString())
            .ConfigureWarnings(x => x.Ignore(InMemoryEventId.TransactionIgnoredWarning)).Options;
        await using var db = new AppDbContext(options);
        db.Wallets.Add(new Wallet { UserId = 10, Balance = 100_000m });
        await db.SaveChangesAsync();
        var service = new AdminWalletService(new WalletRepository(db), new FakeWithdrawalUserRepository(),
            new UnitOfWork(db), new NoopAuditLogService());
        var requestId = Guid.NewGuid().ToString();
        await service.AdjustBalanceAsync(10, 50_000m, "Đối soát", requestId, 99);

        await Assert.ThrowsAsync<ValidationException>(() =>
            service.AdjustBalanceAsync(10, 60_000m, "Đối soát", requestId, 99));

        db.Wallets.Single().Balance.Should().Be(150_000m);
        db.WalletTransactions.Should().ContainSingle();
    }
}
