using System.Reflection;
using FluentAssertions;
using Microsoft.EntityFrameworkCore;
using MoveVN.Application.Modules.Bookings.Services;
using MoveVN.Domain.Entities;

namespace MoveVN.Tests;

public partial class BookingServiceStaffCheckInTests
{
    [Theory]
    [InlineData(false, 160000)]
    [InlineData(true, 30000)]
    public async Task BookingSnapshot_PersistsSelectedPolicy_AndCheckoutUsesFrozenAmounts(bool ownerPolicy, decimal expected)
    {
        var (service, db, _) = CreateService("InProgress", true, true);
        var booking = await db.Bookings.SingleAsync();
        booking.BasePrice = 2_400_000m;
        booking.TotalDays = 3;
        booking.EndDate = DateTime.UtcNow.AddHours(-4);
        var vehicle = await db.Vehicles.SingleAsync();
        if (ownerPolicy)
            db.VehicleSurchargePolicies.Add(new VehicleSurchargePolicy {
                VehicleId = vehicle.Id, FeeType = "LateReturn", Name = "Trả trễ riêng",
                CalculationMethod = "PerHour", UnitPrice = 10_000m
            });
        await db.SaveChangesAsync();

        // Exercise the same persistence step used inside CreateAsync's transaction.
        var snapshot = typeof(BookingService).GetMethod("SnapshotSurchargeTermsAsync", BindingFlags.Instance | BindingFlags.NonPublic)!;
        await (Task)snapshot.Invoke(service, [booking, vehicle, CancellationToken.None])!;
        var saved = await db.BookingSurchargeTerms.AsNoTracking().SingleAsync();
        saved.PolicySource.Should().Be(ownerPolicy ? "Owner" : "System");
        saved.VehicleSurchargePolicyId.HasValue.Should().Be(ownerPolicy);
        vehicle.PricePerDay = 9_000_000m;
        if (ownerPolicy)
            (await db.VehicleSurchargePolicies.SingleAsync()).UnitPrice = 900_000m;
        await db.SaveChangesAsync();

        var report = await service.CreateCheckOutReportAsync(BookingId, OwnerId,
            CheckoutRequest(booking.EndDate.AddHours(3)));
        report.LateReturnFee.Should().Be(expected);
        var fee = await db.BookingSurcharges.SingleAsync();
        fee.BookingSurchargeTermId.Should().Be(saved.Id);
        fee.Amount.Should().Be(expected);
        fee.Status.Should().Be("PendingConfirmation");
    }
}
