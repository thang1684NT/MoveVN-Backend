using FluentAssertions;
using Microsoft.EntityFrameworkCore;
using MoveVN.Application.Common.Exceptions;
using MoveVN.Application.Modules.Bookings.DTOs;
using MoveVN.Domain.Entities;
using Xunit;

namespace MoveVN.Tests;

// Kiem tra lai luat check-in som 2h tren luong checkout moi cua team.
// Dung chung fixture CreateService cua BookingServiceStaffCheckInTests.
public partial class BookingServiceStaffCheckInTests
{
    private static async Task SetStartInHours(
        MoveVN.Infrastructure.Persistence.AppDbContext context, double hours)
    {
        (await context.Bookings.SingleAsync()).StartDate = DateTime.UtcNow.AddHours(hours);
        await context.SaveChangesAsync();
    }

    [Theory]
    [InlineData("Customer", 1)]
    [InlineData("Customer", 2)]
    [InlineData("Staff", 1)]
    [InlineData("Staff", 2)]
    public async Task EarlyCheckIn_WithinTwoHoursAndFreeVehicle_Succeeds(string operation, int hours)
    {
        var (service, context, _) = CreateService("DepositPaid", hasInspectionReport: true, hasActiveContract: true);
        await SetStartInHours(context, hours);

        BookingResponse response = operation == "Customer"
            ? await service.ConfirmCheckInAsync(BookingId, CustomerId)
            : await service.StaffConfirmCheckInAsync(BookingId, StaffId, "Nhan xe som");

        response.Status.Should().Be("InProgress");
    }

    [Theory]
    [InlineData("Create")]
    [InlineData("Customer")]
    [InlineData("Staff")]
    public async Task EarlyCheckIn_MoreThanTwoHours_IsRejected(string operation)
    {
        var (service, context, _) = CreateService("DepositPaid", hasInspectionReport: true, hasActiveContract: true);
        await SetStartInHours(context, 2 + 1.0 / 60);

        Func<Task> act = async () =>
        {
            if (operation == "Create") await service.CreateCheckInReportAsync(BookingId, OwnerId, new CreateInspectionReportRequest());
            else if (operation == "Customer") await service.ConfirmCheckInAsync(BookingId, CustomerId);
            else await service.StaffConfirmCheckInAsync(BookingId, StaffId, "Nhan xe som");
        };

        (await act.Should().ThrowAsync<ValidationException>()).Which.Errors.Should().Contain(e => e.Contains("2 giờ"));
    }

    [Theory]
    [InlineData("Customer")]
    [InlineData("Staff")]
    public async Task EarlyCheckIn_BusyVehicle_IsRejected(string operation)
    {
        var (service, context, _) = CreateService("DepositPaid", hasInspectionReport: true, hasActiveContract: true);
        var booking = await context.Bookings.SingleAsync();
        booking.StartDate = DateTime.UtcNow.AddHours(1);
        context.Bookings.Add(new Booking
        {
            Id = 99,
            VehicleId = booking.VehicleId,
            Status = "InProgress",
            StartDate = DateTime.UtcNow.AddHours(-2),
            EndDate = DateTime.UtcNow.AddMinutes(30),
        });
        await context.SaveChangesAsync();

        Func<Task> act = async () => _ = operation == "Customer"
            ? await service.ConfirmCheckInAsync(BookingId, CustomerId)
            : await service.StaffConfirmCheckInAsync(BookingId, StaffId, "Nhan xe som");

        (await act.Should().ThrowAsync<ValidationException>()).Which.Errors.Should().Contain(e => e.Contains("Xe"));
    }

    [Fact]
    public async Task EarlyCheckIn_ResponseExposesWindowAndReason()
    {
        var (service, context, _) = CreateService("DepositPaid", hasInspectionReport: false, hasActiveContract: true);
        var booking = await context.Bookings.SingleAsync();
        booking.StartDate = DateTime.UtcNow.AddHours(1);
        await context.SaveChangesAsync();

        var response = await service.GetByIdAsync(BookingId, OwnerId, false);
        response.CanCheckInNow.Should().BeTrue();
        response.CheckInOpensAt.Should().Be(booking.StartDate.AddHours(-2));
        response.CheckInUnavailableReason.Should().BeNull();

        await SetStartInHours(context, 3);

        var late = await service.GetByIdAsync(BookingId, OwnerId, false);
        late.CanCheckInNow.Should().BeFalse();
        late.CheckInUnavailableReason.Should().Contain("2 giờ");
    }
}
