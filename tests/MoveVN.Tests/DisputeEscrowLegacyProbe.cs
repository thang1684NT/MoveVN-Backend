using FluentAssertions;
using Microsoft.EntityFrameworkCore;
using MoveVN.Application.Common.Exceptions;

namespace MoveVN.Tests;

public partial class BookingServiceStaffCheckInTests
{
    [BookingPostgresFact]
    public async Task DisputeEscrow_LegacyCheckoutOlderThanActualReturn_ShouldNotReleaseWhileDisputeStillPossible()
    {
        await using var fixture = await BookingPostgresFixture.CreateAsync();
        var (service, cases, trip) = await HeldTrip(fixture.Db, DateTime.UtcNow.AddHours(-47));
        trip.CompletedAt = null;
        (await fixture.Db.InspectionReports.SingleAsync()).CreatedAt = DateTime.UtcNow.AddHours(-49);
        await fixture.Db.SaveChangesAsync();
        var count = await service.AutoReleaseCompletedEscrowAsync(50);
        if (count == 1) await VerifyEscrow(fixture, true);
        var result = await cases.CreateAsync(new() { BookingId = BookingId, ReportType = "Other",
            Description = "Kiểm tra mốc trả xe." }, CustomerId, "Customer");
        result.Status.Should().Be("Open");
        await using var read = fixture.NewDb();
        (await read.Disputes.SingleAsync()).Status.Should().Be("Open");
        (await read.Bookings.SingleAsync()).EscrowStatus.Should().Be("Held");
    }
}
