using FluentAssertions;
using MoveVN.Domain.Entities;
using MoveVN.Infrastructure.Persistence.Repositories.Bookings;

namespace MoveVN.Tests;

public partial class VehicleAvailabilityConsistencyTests
{
    [Fact]
    public async Task Returning_report_uses_actual_handover_even_before_customer_confirms()
    {
        await using var db = Db(); await Seed(db);
        var actual = DateTime.UtcNow.AddMinutes(-30);
        db.Bookings.Add(new() { Id = 81, VehicleId = 1, Status = "Returning",
            StartDate = actual.AddDays(-2), EndDate = actual.AddHours(-4) });
        db.InspectionReports.Add(new() { BookingId = 81, Type = "CheckOut", ActualReturnAt = actual });
        await db.SaveChangesAsync();
        var repo = new BookingRepository(db);
        (await repo.HasCommittedOverlapAsync(1, actual.AddMinutes(59), actual.AddDays(1))).Should().BeTrue();
        (await repo.HasCommittedOverlapAsync(1, actual.AddMinutes(60), actual.AddDays(1))).Should().BeFalse();
        db.Bookings.Single().Status.Should().Be("Returning");
    }

    [Fact]
    public async Task Overdue_trip_without_return_report_blocks_new_future_commitments()
    {
        await using var db = Db(); await Seed(db);
        var now = DateTime.UtcNow;
        db.Bookings.Add(new() { Id = 82, VehicleId = 1, Status = "InProgress",
            StartDate = now.AddDays(-2), EndDate = now.AddHours(-3) });
        await db.SaveChangesAsync();
        (await new BookingRepository(db).HasCommittedOverlapAsync(1, now.AddDays(2), now.AddDays(3)))
            .Should().BeTrue();
    }

    [Fact]
    public async Task Physical_late_return_can_be_recorded_despite_paid_future_reservation()
    {
        await using var db = Db(); await Seed(db);
        var actual = DateTime.UtcNow.AddMinutes(-10);
        db.Bookings.AddRange(
            new Booking { Id = 83, VehicleId = 1, Status = "Returning", StartDate = actual.AddDays(-2), EndDate = actual.AddHours(-3) },
            new Booking { Id = 84, VehicleId = 1, Status = "DepositPaid", StartDate = actual.AddMinutes(-30), EndDate = actual.AddDays(1) });
        db.InspectionReports.Add(new() { BookingId = 83, Type = "CheckOut", ActualReturnAt = actual });
        await db.SaveChangesAsync();
        db.InspectionReports.Single(x => x.BookingId == 83).ActualReturnAt.Should().Be(actual);
        db.Bookings.Single(x => x.Id == 84).Status.Should().Be("DepositPaid");
        (await new BookingRepository(db).HasCommittedOverlapAsync(1, DateTime.UtcNow, actual.AddDays(1), 84))
            .Should().BeTrue();
    }
}
