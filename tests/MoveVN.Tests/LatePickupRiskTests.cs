using FluentAssertions;
using Microsoft.EntityFrameworkCore;
using MoveVN.Domain.Entities;

namespace MoveVN.Tests;

public partial class BookingServiceStaffCheckInTests
{
    [Theory]
    [InlineData(null, null, -60, false)]
    [InlineData("InProgress", null, 60, false)]
    [InlineData("InProgress", null, -60, true)]
    [InlineData("Returning", null, -60, true)]
    [InlineData("Completed", -120, -60, false)]
    [InlineData("Completed", -60, -60, false)]
    [InlineData("Completed", -30, -60, true)]
    [InlineData("Returning", -120, -60, false)]
    [InlineData("Cancelled", null, -60, false)]
    public async Task LatePickupRisk_DetailWarnsOnlyWhenPreviousTripIsOverdueOrDelaysPreparation(
        string? previousStatus, int? returnMinutesBeforePickup, int previousEndMinutesFromNow, bool expected)
    {
        var (service, db, _) = CreateService("DepositPaid", false, true);
        var booking = await db.Bookings.SingleAsync();
        var now = DateTime.UtcNow;
        booking.StartDate = now.AddMinutes(30);
        booking.EndDate = booking.StartDate.AddDays(1);
        if (previousStatus is not null)
        {
            var previous = new Booking {
                Id = BookingId + 1000, BookingCode = "BK-PREVIOUS", VehicleId = booking.VehicleId,
                CustomerId = CustomerId + 1000, OwnerId = OwnerId, Status = previousStatus,
                StartDate = now.AddDays(-2), EndDate = now.AddMinutes(previousEndMinutesFromNow)
            };
            db.Bookings.Add(previous);
            if (returnMinutesBeforePickup.HasValue)
                db.InspectionReports.Add(new InspectionReport {
                    BookingId = previous.Id, Type = "CheckOut", StaffId = OwnerId,
                    ActualReturnAt = booking.StartDate.AddMinutes(returnMinutesBeforePickup.Value), CreatedAt = now
                });
        }
        await db.SaveChangesAsync();

        var detail = await service.GetByIdAsync(BookingId, CustomerId, false);

        detail.HasLatePickupRisk.Should().Be(expected);
    }

    [Theory]
    [InlineData("Approved", 1, true)]
    [InlineData("DepositPaid", 1, true)]
    [InlineData("Approved", 25, false)]
    [InlineData("Pending", 1, false)]
    [InlineData("InProgress", 1, false)]
    public async Task LatePickupRisk_DetailRespectsBookingStatusAndAcceptanceWindow(string status, int pickupHoursFromNow, bool expected)
    {
        var (service, db, _) = CreateService(status, false, true);
        var booking = await db.Bookings.SingleAsync();
        var now = DateTime.UtcNow;
        booking.StartDate = now.AddHours(pickupHoursFromNow);
        booking.EndDate = booking.StartDate.AddDays(1);
        db.Bookings.Add(new Booking {
            Id = BookingId + 1000, BookingCode = "BK-PREVIOUS", VehicleId = booking.VehicleId,
            CustomerId = CustomerId + 1000, OwnerId = OwnerId, Status = "InProgress",
            StartDate = now.AddDays(-2), EndDate = now.AddHours(-1)
        });
        await db.SaveChangesAsync();

        var detail = await service.GetByIdAsync(BookingId, CustomerId, false);

        detail.HasLatePickupRisk.Should().Be(expected);
    }
}
