using FluentAssertions;
using Microsoft.EntityFrameworkCore;
using MoveVN.Application.Common.Helpers;
using MoveVN.Infrastructure.Persistence.Repositories;
using MoveVN.Infrastructure.Persistence.Repositories.Bookings;

namespace MoveVN.Tests;

public partial class VehicleAvailabilityConsistencyTests
{
    [Fact]
    public void Turnaround_PostgresQueryTranslatesIncludingActualReturnWithoutDatabaseAccess()
    {
        using var db = new MoveVN.Infrastructure.Persistence.AppDbContext(
            new DbContextOptionsBuilder<MoveVN.Infrastructure.Persistence.AppDbContext>()
                .UseNpgsql("Host=127.0.0.1;Port=1;Database=offline;Username=offline").Options);
        var helper = typeof(BookingRepository).Assembly.GetType("MoveVN.Infrastructure.Persistence.Repositories.VehicleAvailabilityQuery")!;
        var query = (IQueryable<long>)helper.GetMethod("UnavailableVehicleIds")!
            .Invoke(null, new object?[] { db, Utc(Start), Utc(Start.AddDays(1)), null, true })!;
        query.ToQueryString().Should().Contain("actual_return_at").And.Contain("UNION");
    }
    [Theory]
    [InlineData(0, true)]
    [InlineData(59, true)]
    [InlineData(60, false)]
    [InlineData(61, false)]
    public async Task Turnaround_AfterPreviousBooking_SearchAndValidationAgree(int minutes, bool conflict)
    {
        await using var db = Db(); await Seed(db);
        var end = Start.AddHours(2);
        db.Bookings.Add(new() { Id = 1, VehicleId = 1, Status = "DepositPaid", StartDate = Utc(Start), EndDate = Utc(end) });
        await db.SaveChangesAsync();
        var candidateStart = end.AddMinutes(minutes);
        (await new BookingRepository(db).HasOverlapAsync(1, candidateStart, candidateStart.AddDays(1))).Should().Be(conflict);
        (await SearchFindsCar(db, candidateStart, candidateStart.AddDays(1))).Should().Be(!conflict);
        var busy = (await new VehicleCatalogRepository(db).GetVehicleBusyPeriodsAsync(1)).Single();
        busy.StartAt.Should().Be(Utc(Start)); busy.EndAt.Should().Be(Utc(end));
        busy.UnavailableFrom.Should().Be(Utc(Start).AddHours(-1));
        busy.UnavailableUntil.Should().Be(Utc(end).AddHours(1));
    }

    [Theory]
    [InlineData(0, true)]
    [InlineData(59, true)]
    [InlineData(60, false)]
    public async Task Turnaround_BeforeFollowingBooking_RequiresTheSameGap(int minutes, bool conflict)
    {
        await using var db = Db(); await Seed(db);
        db.Bookings.Add(new() { Id = 1, VehicleId = 1, Status = "Approved", StartDate = Utc(Start), EndDate = Utc(Start.AddDays(1)) });
        await db.SaveChangesAsync();
        var candidateEnd = Start.AddMinutes(-minutes);
        (await new BookingRepository(db).HasOverlapAsync(1, candidateEnd.AddHours(-3), candidateEnd)).Should().Be(conflict);
        (await SearchFindsCar(db, candidateEnd.AddHours(-3), candidateEnd)).Should().Be(!conflict);
    }

    [Theory]
    [InlineData("Returned")]
    [InlineData("Completed")]
    public async Task Turnaround_ReturnedTripRetainsPreparationHour(string status)
    {
        await using var db = Db(); await Seed(db);
        var end = Start.AddHours(2);
        db.Bookings.Add(new() { Id = 1, VehicleId = 1, Status = status, StartDate = Utc(Start), EndDate = Utc(end) });
        await db.SaveChangesAsync();
        var repo = new BookingRepository(db);
        (await repo.HasOverlapAsync(1, end.AddMinutes(30), end.AddDays(1))).Should().BeTrue();
        (await repo.HasOverlapAsync(1, end.AddHours(1), end.AddDays(1))).Should().BeFalse();
        (await repo.HasOverlapAsync(1, Start, end)).Should().BeFalse();
        var busy = (await new VehicleCatalogRepository(db).GetVehicleBusyPeriodsAsync(1)).Single();
        busy.Type.Should().Be("preparation"); busy.UnavailableFrom.Should().Be(Utc(end));
    }

    [Fact]
    public async Task Turnaround_CrossesVietnamMidnightWithoutAddingAnExtraRentalDay()
    {
        await using var db = Db(); await Seed(db);
        var end = Start.Date.AddHours(23.5);
        db.Bookings.Add(new() { Id = 1, VehicleId = 1, Status = "DepositPaid", StartDate = Utc(Start), EndDate = Utc(end) });
        await db.SaveChangesAsync();
        var repo = new BookingRepository(db);
        (await repo.HasOverlapAsync(1, end.Date.AddDays(1), end.AddDays(1))).Should().BeTrue();
        (await repo.HasOverlapAsync(1, end.AddHours(1), end.AddDays(1))).Should().BeFalse();
        var calendar = (await new VehicleCatalogRepository(db).GetVehicleBusyPeriodsAsync(1)).Single();
        calendar.EndDate.Should().Be(RentalAvailabilityRules.VietnamDate(Utc(end)));
        calendar.UnavailableUntil.Should().Be(Utc(end).AddHours(1));
    }

    [Theory]
    [InlineData(-120)]
    [InlineData(120)]
    public async Task Turnaround_ActualReturnControlsPreparationForFinishedTrip(int difference)
    {
        await using var db = Db(); await Seed(db);
        var scheduledEnd = Start.AddDays(1);
        var actual = scheduledEnd.AddMinutes(difference);
        db.Bookings.Add(new() { Id = 1, VehicleId = 1, Status = "Completed", StartDate = Utc(Start), EndDate = Utc(scheduledEnd) });
        db.InspectionReports.Add(new() { BookingId = 1, Type = "CheckOut", ActualReturnAt = Utc(actual) });
        await db.SaveChangesAsync();
        var repo = new BookingRepository(db);
        (await repo.HasOverlapAsync(1, actual.AddMinutes(59), actual.AddDays(1))).Should().BeTrue();
        (await repo.HasOverlapAsync(1, actual.AddHours(1), actual.AddDays(1))).Should().BeFalse();
        var busy = (await new VehicleCatalogRepository(db).GetVehicleBusyPeriodsAsync(1)).Single();
        busy.UnavailableUntil.Should().Be(Utc(actual).AddHours(1));
    }

    [Fact]
    public async Task Turnaround_DepositWinnerCancelsUnpaidRequestsInsideBuffer_ButCommittedTripsBlockPayment()
    {
        await using var db = Db(); await Seed(db);
        var nextStart = Start.AddHours(3);
        db.Bookings.Add(new() { Id = 1, VehicleId = 1, Status = "Pending", StartDate = Utc(nextStart), EndDate = Utc(nextStart.AddHours(2)) });
        await db.SaveChangesAsync();
        var repo = new BookingRepository(db);
        (await repo.GetOverlappingBookingsAsync(1, Utc(Start), Utc(Start.AddHours(2.5)))).Should().ContainSingle();
        (await repo.HasCommittedOverlapAsync(1, Utc(Start), Utc(Start.AddHours(2.5)))).Should().BeFalse();
        db.Bookings.Single().Status = "DepositPaid"; await db.SaveChangesAsync();
        (await repo.HasCommittedOverlapAsync(1, Utc(Start), Utc(Start.AddHours(2.5)))).Should().BeTrue();
    }
}
