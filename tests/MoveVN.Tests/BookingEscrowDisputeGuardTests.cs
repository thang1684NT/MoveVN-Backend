using FluentAssertions;
using Microsoft.EntityFrameworkCore;
using MoveVN.Domain.Entities;

namespace MoveVN.Tests;
public partial class BookingWalletServiceTests
{
    [Fact]
    public async Task EscrowRelease_RechecksOpenDisputeBeforeCreditingEitherWallet()
    {
        var (service, db) = CreateService(Guid.NewGuid().ToString());
        var booking = await SeedDepositPaidBookingAsync(db, DateTime.UtcNow.AddDays(5));
        booking.Status = "Completed";
        db.Disputes.Add(new Dispute { BookingId = booking.Id, Status = "Open" });
        await db.SaveChangesAsync();
        var balance = (await db.Wallets.SingleAsync(w => w.UserId == CustomerId)).Balance;
        await Assert.ThrowsAsync<MoveVN.Application.Common.Exceptions.ValidationException>(() => service.ReleaseCompletedEscrowAsync(booking, DateTime.UtcNow));
        booking.EscrowStatus.Should().Be("Held");
        booking.EscrowSettledAt.Should().BeNull();
        db.WalletTransactions.Should().BeEmpty();
        (await db.Wallets.SingleAsync(w => w.UserId == CustomerId)).Balance.Should().Be(balance);
    }
}
