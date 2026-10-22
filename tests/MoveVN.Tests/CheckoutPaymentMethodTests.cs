using FluentAssertions;
using Microsoft.EntityFrameworkCore;
using MoveVN.Application.Common.Exceptions;
using MoveVN.Application.Modules.Bookings.DTOs;
using MoveVN.Domain.Entities;

namespace MoveVN.Tests;
public partial class BookingServiceStaffCheckInTests
{
    [Fact]
    public async Task CheckoutPayment_MissingChoice_DoesNotConfirmOrDebitWallet()
    {
        var wallet = new FakeDisputeBookingWalletService();
        var (service, db, _) = CreateService("Returning", true, true, seedCheckOut: true, wallet: wallet);
        db.BookingSurcharges.Add(new() { BookingId = BookingId, FeeType = "Custom", Status = "PendingConfirmation", Amount = 225000 });
        await db.SaveChangesAsync();
        await Assert.ThrowsAsync<ValidationException>(() => service.ConfirmCheckOutWithPaymentAsync(BookingId, CustomerId, new() { ExpectedVersion = 1 }));
        (await db.Bookings.SingleAsync()).Status.Should().Be("Returning");
        (await db.BookingSurcharges.SingleAsync()).Status.Should().Be("PendingConfirmation");
        wallet.SurchargeCollectionCalls.Should().Be(0);
    }

    [Fact]
    public async Task CheckoutPayment_External_WaitsForOwnerAndNeverDebitsWallet()
    {
        var wallet = new FakeDisputeBookingWalletService();
        var (service, db, _) = CreateService("Returning", true, true, seedCheckOut: true, wallet: wallet);
        db.BookingSurcharges.Add(new() { BookingId = BookingId, FeeType = "Custom", Name = "Mũ", Status = "PendingConfirmation", Amount = 150000 });
        await db.SaveChangesAsync();
        var booking = await service.ConfirmCheckOutWithPaymentAsync(BookingId, CustomerId, new() { ExpectedVersion = 1, PaymentMethod = "External" });
        booking.Status.Should().Be("Returned"); booking.ExternalPendingSurchargeAmount.Should().Be(150000); booking.OutstandingSurchargeAmount.Should().Be(150000);
        wallet.SurchargeCollectionCalls.Should().Be(0);
        var report = (await service.GetInspectionReportsAsync(BookingId, CustomerId, false)).Single(r => r.Type == "CheckOut");
        report.PendingSurchargeAmount.Should().Be(0); report.PaidSurchargeAmount.Should().Be(0); report.OutstandingSurchargeAmount.Should().Be(150000);
        await Assert.ThrowsAsync<ValidationException>(() => service.SettleCheckoutSurchargesAsync(BookingId, CustomerId, new() { Action = "ConfirmExternal", ExpectedVersion = 1, Note = "Customer cannot confirm" }));
        await Assert.ThrowsAsync<ValidationException>(() => service.SettleCheckoutSurchargesAsync(BookingId, OwnerId, new() { Action = "ConfirmExternal", ExpectedVersion = 1 }));
        booking = await service.SettleCheckoutSurchargesAsync(BookingId, OwnerId, new() { Action = "ConfirmExternal", ExpectedVersion = 1, Note = "Đã nhận đủ tiền mặt" });
        booking.OutstandingSurchargeAmount.Should().Be(0); booking.ExternalPaidSurchargeAmount.Should().Be(150000);
        (await db.BookingSurcharges.SingleAsync()).Status.Should().Be("PaidExternal");
        report = (await service.GetInspectionReportsAsync(BookingId, CustomerId, false)).Single(r => r.Type == "CheckOut");
        report.PaidSurchargeAmount.Should().Be(150000); report.ExternalPaidSurchargeAmount.Should().Be(150000);
        await service.SettleCheckoutSurchargesAsync(BookingId, OwnerId, new() { Action = "ConfirmExternal", ExpectedVersion = 1, Note = "Retry" });
        await service.SettleCheckoutSurchargesAsync(BookingId, CustomerId, new() { Action = "Wallet", ExpectedVersion = 1 });
        wallet.SurchargeCollectionCalls.Should().Be(0);
    }

    [Fact]
    public async Task CheckoutPayment_CustomerCanSwitchOutstandingFees_AlreadyPaidFeesRemainUntouched()
    {
        var wallet = new FakeDisputeBookingWalletService();
        var (service, db, _) = CreateService("Returned", true, true, seedCheckOut: true, wallet: wallet);
        db.BookingSurcharges.AddRange(new BookingSurcharge { BookingId = BookingId, FeeType = "LateReturn", Status = "Charged", Amount = 20000 }, new BookingSurcharge { BookingId = BookingId, FeeType = "Custom", Status = "Unpaid", Amount = 100000 });
        await db.SaveChangesAsync();
        await service.SettleCheckoutSurchargesAsync(BookingId, CustomerId, new() { Action = "External", ExpectedVersion = 1 });
        (await db.BookingSurcharges.SingleAsync(f => f.Amount == 100000)).Status.Should().Be("ExternalPending");
        wallet.SurchargeCollectionCalls.Should().Be(0);
        await service.SettleCheckoutSurchargesAsync(BookingId, CustomerId, new() { Action = "Wallet", ExpectedVersion = 1 });
        (await db.BookingSurcharges.SingleAsync(f => f.Amount == 100000)).Status.Should().Be("Unpaid");
        (await db.BookingSurcharges.SingleAsync(f => f.Amount == 20000)).Status.Should().Be("Charged");
        wallet.SurchargeCollectionCalls.Should().Be(1);
    }

    [Theory]
    [InlineData("External", 99, 1, false)]
    [InlineData("Wallet", 99, 1, false)]
    [InlineData("External", 20, 9, false)]
    [InlineData("External", 20, 1, true)]
    public async Task CheckoutPayment_BlocksUnauthorizedStaleOrDisputedPayment(string action, long actor, int version, bool disputed)
    {
        var wallet = new FakeDisputeBookingWalletService();
        var (service, db, _) = CreateService("Returned", true, true, seedCheckOut: true, wallet: wallet);
        db.BookingSurcharges.Add(new() { BookingId = BookingId, FeeType = "Custom", Status = "Unpaid", Amount = 100000 });
        if (disputed) db.Disputes.Add(new() { BookingId = BookingId, Status = "Open" });
        await db.SaveChangesAsync();
        // Resolve the fixture's customer ID without assuming its numeric value.
        if (actor == 20) actor = CustomerId;
        await Assert.ThrowsAsync<ValidationException>(() => service.SettleCheckoutSurchargesAsync(BookingId, actor, new() { Action = action, ExpectedVersion = version }));
        (await db.BookingSurcharges.SingleAsync()).Status.Should().Be("Unpaid");
        wallet.SurchargeCollectionCalls.Should().Be(0);
    }
}

public partial class BookingWalletServiceTests
{
    [Fact]
    public async Task CheckoutPayment_BackgroundCollectionIgnoresExternalPendingAndPaidExternal()
    {
        var (service, db) = CreateService(Guid.NewGuid().ToString());
        var booking = await SeedDepositPaidBookingAsync(db, DateTime.UtcNow.AddDays(5)); booking.Status = "Returned";
        db.Wallets.Add(new Wallet { UserId = OwnerId });
        db.BookingSurcharges.AddRange(new BookingSurcharge { BookingId = booking.Id, FeeType = "Custom", Status = "ExternalPending", Amount = 20000 }, new BookingSurcharge { BookingId = booking.Id, FeeType = "Cleaning", Status = "PaidExternal", Amount = 10000 });
        await db.SaveChangesAsync();
        (await service.TryCollectUnpaidSurchargesAsync(booking, DateTime.UtcNow)).Should().Be(0);
        (await db.Wallets.SingleAsync(w => w.UserId == CustomerId)).Balance.Should().Be(100000);
        (await db.Wallets.SingleAsync(w => w.UserId == OwnerId)).Balance.Should().Be(0);
    }
}
