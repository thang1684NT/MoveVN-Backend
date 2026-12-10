using FluentAssertions;
using Microsoft.EntityFrameworkCore;
using MoveVN.Application.Common.Exceptions;
using MoveVN.Domain.Entities;

namespace MoveVN.Tests;

public partial class BookingServiceStaffCheckInTests
{
    [Theory]
    [InlineData("LateReturn", "Unpaid")]
    [InlineData("ExcessMileage", "ExternalPending")]
    [InlineData("Cleaning", "PendingConfirmation")]
    [InlineData("Deodorization", "Unpaid")]
    [InlineData("Custom", "ExternalPending")]
    public async Task ReceiptPhase_UnsettledFeeBlocksCompletionWithoutMutation(string type, string status)
    {
        var (service, db, _) = CreateService("Returned", true, true, seedCheckOut: true);
        db.BookingSurcharges.Add(new() { BookingId = BookingId, FeeType = type, Status = status, Amount = 50000 });
        await db.SaveChangesAsync();
        var error = await Assert.ThrowsAsync<ValidationException>(() => service.OwnerConfirmReceiptAsync(BookingId, OwnerId));
        error.Errors.Should().Contain(message => message.Contains("phụ phí"));
        var booking = await db.Bookings.SingleAsync();
        booking.Status.Should().Be("Returned"); booking.CompletedAt.Should().BeNull();
        (await db.BookingSurcharges.SingleAsync()).Status.Should().Be(status);
        db.BookingStatusHistory.Should().BeEmpty(); db.WalletTransactions.Should().BeEmpty();
    }

    [Theory]
    [InlineData("Charged")]
    [InlineData("PaidExternal")]
    [InlineData("Waived")]
    [InlineData("Cancelled")]
    public async Task ReceiptPhase_PaidOrWaivedFeesAllowCompletion(string status)
    {
        var (service, db, _) = CreateService("Returned", true, true, seedCheckOut: true);
        db.BookingSurcharges.Add(new() { BookingId = BookingId, FeeType = "Custom", Status = status, Amount = 50000 });
        await db.SaveChangesAsync();
        (await service.OwnerConfirmReceiptAsync(BookingId, OwnerId)).Status.Should().Be("Completed");
        (await db.BookingSurcharges.SingleAsync()).Status.Should().Be(status);
        db.WalletTransactions.Should().BeEmpty();
    }

    [Fact]
    public async Task ReceiptPhase_DirectPaymentMustBeConfirmedBeforeVehicleReceipt()
    {
        var (service, db, _) = CreateService("Returning", true, true, seedCheckOut: true);
        db.BookingSurcharges.Add(new() { BookingId = BookingId, FeeType = "Custom", Status = "PendingConfirmation", Amount = 50000 });
        await db.SaveChangesAsync();
        await Assert.ThrowsAsync<ValidationException>(() => service.OwnerConfirmReceiptAsync(BookingId, OwnerId));
        await service.ConfirmCheckOutWithPaymentAsync(BookingId, CustomerId, new() { ExpectedVersion = 1, PaymentMethod = "External" });
        await Assert.ThrowsAsync<ValidationException>(() => service.OwnerConfirmReceiptAsync(BookingId, OwnerId));
        await service.SettleCheckoutSurchargesAsync(BookingId, OwnerId, new() { ExpectedVersion = 1, Action = "ConfirmExternal", Note = "Đã nhận đủ 50.000đ chuyển khoản." });
        (await db.Bookings.SingleAsync()).Status.Should().Be("Returned");
        (await service.OwnerConfirmReceiptAsync(BookingId, OwnerId)).Status.Should().Be("Completed");
        (await db.BookingSurcharges.SingleAsync()).Status.Should().Be("PaidExternal");
        db.WalletTransactions.Should().BeEmpty();
    }

    [Fact]
    public async Task ReceiptPhase_MissingOrRevisionReportCannotComplete()
    {
        var (service, db, _) = CreateService("Returned", true, true);
        await Assert.ThrowsAsync<ValidationException>(() => service.OwnerConfirmReceiptAsync(BookingId, OwnerId));
        db.InspectionReports.Add(new() { BookingId = BookingId, Type = "CheckOut", RequiresRevision = true });
        await db.SaveChangesAsync();
        await Assert.ThrowsAsync<ValidationException>(() => service.OwnerConfirmReceiptAsync(BookingId, OwnerId));
        (await db.Bookings.SingleAsync()).Status.Should().Be("Returned");
    }

    [Theory]
    [InlineData("PendingConfirmation", 0)]
    [InlineData("Unpaid", 0)]
    [InlineData("ExternalPending", 0)]
    [InlineData("PaidExternal", 1)]
    [InlineData("Charged", 1)]
    [InlineData("Waived", 1)]
    public async Task ReceiptPhase_AutomaticCompletionAlsoWaitsForPayment(string feeStatus, int completed)
    {
        var (service, db, booking, _) = CreateAutoConfirmService(status: "Returned");
        booking.ReturnedAt = DateTime.UtcNow.AddHours(-80);
        db.BookingSurcharges.Add(new() { BookingId = BookingId, FeeType = "Custom", Status = feeStatus, Amount = 50000 });
        await db.SaveChangesAsync();
        (await service.AutoConfirmOwnerReceiptAsync(50)).Should().Be(completed);
        booking.Status.Should().Be(completed == 1 ? "Completed" : "Returned");
        (await db.BookingSurcharges.SingleAsync()).Status.Should().Be(feeStatus);
        db.WalletTransactions.Should().BeEmpty();
    }

    [Fact]
    public async Task ReceiptPhase_UnpaidOlderBookingDoesNotBlockAutomaticBatch()
    {
        var (service, db, unpaid, _) = CreateAutoConfirmService(status: "Returned");
        unpaid.ReturnedAt = DateTime.UtcNow.AddHours(-90);
        db.BookingSurcharges.Add(new() { BookingId = BookingId, FeeType = "Custom", Status = "ExternalPending", Amount = 50000 });
        var ready = new Booking { Id = BookingId + 1, BookingCode = "BK-READY", CustomerId = CustomerId, OwnerId = OwnerId, VehicleId = 91,
            Status = "Returned", StartDate = DateTime.UtcNow.AddDays(-5), EndDate = DateTime.UtcNow.AddDays(-4), ReturnedAt = DateTime.UtcNow.AddHours(-80) };
        db.Bookings.Add(ready);
        db.InspectionReports.Add(new() { BookingId = ready.Id, Type = "CheckOut" });
        await db.SaveChangesAsync();
        (await service.AutoConfirmOwnerReceiptAsync(1)).Should().Be(1);
        ready.Status.Should().Be("Completed"); unpaid.Status.Should().Be("Returned");
        (await db.BookingSurcharges.SingleAsync()).Status.Should().Be("ExternalPending");
    }
}
