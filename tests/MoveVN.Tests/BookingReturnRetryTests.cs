using FluentAssertions;
using Microsoft.EntityFrameworkCore;
using MoveVN.Domain.Entities;
using MoveVN.Application.Common.Exceptions;

namespace MoveVN.Tests;
public partial class BookingServiceStaffCheckInTests
{
    [Theory]
    [InlineData("Suspended", false)]
    [InlineData("Approved", true)]
    public async Task Approval_RejectsVehicleUnavailableSinceRequest(string status, bool held)
    {
        var (service, db, _) = CreateService("Pending", false, false, startDateOffsetDays: 3);
        var booking = await db.Bookings.SingleAsync();
        var vehicle = await db.Vehicles.SingleAsync(v => v.Id == booking.VehicleId);
        vehicle.Status = status;
        vehicle.ModerationHoldReportId = held ? Guid.NewGuid() : null;
        await db.SaveChangesAsync();
        await Assert.ThrowsAsync<ValidationException>(() => service.ApproveAsync(BookingId, OwnerId));
        booking.Status.Should().Be("Pending");
    }

    [Theory]
    [InlineData("Returned")]
    [InlineData("Completed")]
    public async Task ConfirmReturn_RetryReturnsCurrentStateWithoutRecharging(string status)
    {
        var (service, db, _) = CreateService(status, true, true, seedCheckOut: true);
        var first = await service.ConfirmCheckOutAsync(BookingId, CustomerId);
        var second = await service.ConfirmCheckOutAsync(BookingId, CustomerId);
        first.Status.Should().Be(status);
        second.Status.Should().Be(status);
        db.WalletTransactions.Should().BeEmpty();
        (await db.Bookings.SingleAsync()).Status.Should().Be(status);
    }
}
