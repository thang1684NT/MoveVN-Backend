using FluentAssertions;
using Microsoft.EntityFrameworkCore;
using MoveVN.Application.Common.Exceptions;
using MoveVN.Domain.Entities;

namespace MoveVN.Tests;
public partial class BookingServiceStaffCheckInTests
{
    [Fact]
    public async Task OwnerReceipt_WaitsForSurchargePayment()
    {
        var (service, db, _) = CreateService("Returned", true, true, seedCheckOut: true);
        db.BookingSurcharges.Add(new BookingSurcharge { BookingId = BookingId, FeeType = "LateReturn", Amount = 100000, Status = "Unpaid" });
        await db.SaveChangesAsync();
        await Assert.ThrowsAsync<ValidationException>(() => service.OwnerConfirmReceiptAsync(BookingId, OwnerId));
        (await db.Bookings.SingleAsync()).Status.Should().Be("Returned");
        (await db.BookingSurcharges.SingleAsync()).Status.Should().Be("Unpaid");
        db.WalletTransactions.Should().BeEmpty();
    }

    [Fact]
    public async Task DisputedReturn_OwnerCannotMarkCompletedUntilMonetaryDisputeIsResolved()
    {
        var (service, db, _) = CreateService("Returned", true, true, seedCheckOut: true);
        var dispute = new Dispute { BookingId = BookingId, Status = "Open" };
        db.Disputes.Add(dispute); await db.SaveChangesAsync();
        await Assert.ThrowsAsync<ValidationException>(() => service.OwnerConfirmReceiptAsync(BookingId, OwnerId));
        (await db.Bookings.SingleAsync()).Status.Should().Be("Returned");
        dispute.Status = "Resolved"; await db.SaveChangesAsync();
        (await service.OwnerConfirmReceiptAsync(BookingId, OwnerId)).Status.Should().Be("Completed");
    }
}
