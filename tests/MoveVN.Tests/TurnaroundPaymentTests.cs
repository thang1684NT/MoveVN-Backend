using FluentAssertions;
using Microsoft.EntityFrameworkCore;
using MoveVN.Application.Common.Exceptions;
using MoveVN.Application.Modules.Payments.DTOs;
using MoveVN.Domain.Entities;

namespace MoveVN.Tests;

public partial class PaymentServiceWalletDepositTests
{
    [Fact]
    public async Task Turnaround_WalletPaymentRejectsConflictWithoutDebiting()
    {
        var (service, db, _, _) = CreateService(Guid.NewGuid().ToString());
        var (customer, _, id) = await SeedApprovedBookingWithWalletAsync(db, 500_000m, 200_000m);
        var booking = await db.Bookings.SingleAsync();
        db.Bookings.Add(new Booking { VehicleId = booking.VehicleId, Status = "DepositPaid",
            StartDate = booking.EndDate.AddMinutes(30), EndDate = booking.EndDate.AddDays(1) });
        await db.SaveChangesAsync();
        await Assert.ThrowsAsync<ValidationException>(() => service.PayDepositWithWalletAsync(id, customer));
        (await db.Wallets.SingleAsync()).Balance.Should().Be(500_000m);
        (await db.WalletTransactions.CountAsync()).Should().Be(0);
        booking.Status.Should().Be("Approved");
    }

    [Fact]
    public async Task Turnaround_PayOsMoneyArrivingAfterConflictIsCreditedToWalletOnce()
    {
        var (service, db, _, _) = CreateService(Guid.NewGuid().ToString());
        var (customer, _, id) = await SeedApprovedBookingWithWalletAsync(db, 0m, 200_000m);
        var booking = await db.Bookings.SingleAsync();
        db.Bookings.Add(new Booking { VehicleId = booking.VehicleId, Status = "DepositPaid",
            StartDate = booking.EndDate.AddMinutes(30), EndDate = booking.EndDate.AddDays(1) });
        db.Payments.Add(new Payment { BookingId = id, PayerId = customer, Type = "BookingDeposit", Amount = 200_000m, OrderCode = 888, Status = "Pending" });
        await db.SaveChangesAsync();
        var data = new WebhookPaymentData(888, 200_000, "bank", "link");
        await service.HandlePaymentConfirmedAsync(data);
        await service.HandlePaymentConfirmedAsync(data);
        (await db.Wallets.SingleAsync()).Balance.Should().Be(200_000m);
        (await db.Payments.SingleAsync()).Status.Should().Be("Refunded");
        booking.EscrowAmount.Should().Be(0m);
        booking.Status.Should().Be("Approved");
        (await db.WalletTransactions.CountAsync()).Should().Be(1);
    }
}
