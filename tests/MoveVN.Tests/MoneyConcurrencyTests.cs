using Microsoft.EntityFrameworkCore;
using MoveVN.Domain.Entities;
using MoveVN.Infrastructure.Persistence;

namespace MoveVN.Tests;

public class MoneyConcurrencyTests
{
    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public async Task ConcurrentWalletDebits_CannotOverwriteEachOther(bool asyncSave)
    {
        var options = new DbContextOptionsBuilder<AppDbContext>()
            .UseInMemoryDatabase(Guid.NewGuid().ToString()).Options;
        await using var first = new AppDbContext(options);
        first.Wallets.Add(new Wallet { Id = 1, UserId = 1, Balance = 1_000_000m });
        await first.SaveChangesAsync();
        await using var second = new AppDbContext(options);
        var stale = await second.Wallets.SingleAsync();
        first.Wallets.Local.Single().Balance -= 700_000m;
        stale.Balance -= 600_000m;
        if (asyncSave) await first.SaveChangesAsync();
        else first.SaveChanges();
        if (asyncSave) await Assert.ThrowsAsync<DbUpdateConcurrencyException>(() => second.SaveChangesAsync());
        else Assert.Throws<DbUpdateConcurrencyException>(() => second.SaveChanges());
        await using var verify = new AppDbContext(options);
        var wallet = await verify.Wallets.SingleAsync();
        Assert.Equal(300_000m, wallet.Balance);
        Assert.Equal(2, wallet.Version);
    }

    [Theory]
    [InlineData("Withdrawal")]
    [InlineData("Booking")]
    [InlineData("Payment")]
    [InlineData("Contract")]
    public async Task StaleFinancialStateTransition_IsRejected(string kind)
    {
        var options = new DbContextOptionsBuilder<AppDbContext>()
            .UseInMemoryDatabase(Guid.NewGuid().ToString()).Options;
        await using var first = new AppDbContext(options);
        object entity = kind switch
        {
            "Withdrawal" => new WithdrawalRequest { Id = 1, Status = "Pending" },
            "Booking" => new Booking { Id = 1, Status = "Approved" },
            "Payment" => new Payment { Id = 1, Status = "Pending" },
            _ => new Contract { Id = 1, Status = "PendingSigning" }
        };
        first.Add(entity);
        await first.SaveChangesAsync();
        await using var second = new AppDbContext(options);
        var stale = await second.FindAsync(entity.GetType(), 1L);
        first.Entry(entity).Property("Status").CurrentValue = "Completed";
        second.Entry(stale!).Property("Status").CurrentValue = "Cancelled";
        await first.SaveChangesAsync();
        await Assert.ThrowsAsync<DbUpdateConcurrencyException>(() => second.SaveChangesAsync());
    }
}
