using FluentAssertions;
using Microsoft.EntityFrameworkCore;
using MoveVN.Domain.Entities;
using MoveVN.Infrastructure.Persistence;
using MoveVN.Infrastructure.Persistence.Repositories;
using MoveVN.Infrastructure.Persistence.Repositories.Bookings;

namespace MoveVN.Tests;

public partial class VehicleAvailabilityConsistencyTests
{
    [Theory]
    [InlineData(1)]
    [InlineData(3)]
    public async Task Early_handover_reserves_actual_interval_without_changing_scheduled_start(int earlyHours)
    {
        await using var db = Db();
        await Seed(db);
        // Planned pickup is just after midnight in Vietnam; early pickup is
        // on the previous day, and must appear on that day in the calendar.
        var planned = Start.Date.AddDays(1).AddMinutes(30);
        var actual = planned.AddHours(-earlyHours);
        db.Bookings.Add(new Booking { Id = 12, VehicleId = 1, Status = "InProgress", StartDate = Utc(planned), EndDate = Utc(planned.AddDays(1)) });
        db.BookingStatusHistory.Add(new BookingStatusHistory { BookingId = 12, ToStatus = "InProgress", CreatedAt = Utc(actual) });
        await db.SaveChangesAsync();
        var intervalEnd = actual.AddMinutes(30);
        (await new BookingRepository(db).HasOverlapAsync(1, Utc(actual), Utc(intervalEnd))).Should().BeTrue();
        (await SearchFindsCar(db, Utc(actual), Utc(intervalEnd))).Should().BeFalse();
        var periods = await new VehicleCatalogRepository(db).GetVehicleBusyPeriodsAsync(1);
        periods.Should().ContainSingle(p => p.StartDate == DateOnly.FromDateTime(actual));
        (await db.Bookings.SingleAsync()).StartDate.Should().Be(Utc(planned));
    }

    private static DateTime Start => new(DateTime.UtcNow.Year + 1, 10, 3, 8, 0, 0, DateTimeKind.Unspecified);
    private static DateTime Utc(DateTime local) => new DateTimeOffset(local, TimeSpan.FromHours(7)).UtcDateTime;
    private static AppDbContext Db() => new(new DbContextOptionsBuilder<AppDbContext>()
        .UseInMemoryDatabase(Guid.NewGuid().ToString()).Options);

    private static async Task Seed(AppDbContext db)
    {
        db.Area.Add(new() { Id = 1, Province = "Thành phố Đà Nẵng", District = "Phường Hải Châu", PricingRegionId = 1 });
        db.Users.Add(new() { Id = 9, Status = "Active" });
        db.Vehicles.Add(new() { Id = 1, OwnerId = 9, AreaId = 1, VehicleType = "Car", Status = VehicleStatus.Approved });
        await db.SaveChangesAsync();
    }

    private static async Task<bool> SearchFindsCar(AppDbContext db, DateTime? start, DateTime? end,
        string province = "Da Nang", string? district = null, string? keyword = null)
    {
        var found = await new VehicleCatalogRepository(db).GetAvailableVehiclesAsync(
            type: "Car", keyword: keyword, sortBy: null, page: 1, pageSize: 5,
            brandId: null, modelId: null, fuelType: null, seatCount: null, transmission: null,
            bodyType: null, bikeType: null, engineCapacity: null, priceFrom: null, priceTo: null,
            featureIds: null, searchStartDate: start, searchEndDate: end, province: province, district: district);
        return found.Items.Any(x => x.Id == 1);
    }

    [Theory]
    [InlineData("vf9", true)]
    [InlineData("VF 9", true)]
    [InlineData("VF-9", true)]
    [InlineData("VinFast vf9", true)]
    [InlineData("vf8", false)]
    public async Task Compact_catalog_model_names_find_the_same_published_car(string keyword, bool expected)
    {
        await using var db = Db();
        await Seed(db);
        db.VehicleBrand.Add(new() { Id = 2, Name = "VinFast", VehicleType = "Car" });
        db.VehicleModel.Add(new() { Id = 4, BrandId = 2, Name = "VF 9" });
        var car = await db.Vehicles.SingleAsync(); car.BrandId = 2; car.ModelId = 4;
        await db.SaveChangesAsync();
        (await SearchFindsCar(db, null, null, keyword: keyword)).Should().Be(expected);
    }

    [Theory]
    [InlineData("Da Nang", "Hai Chau")]
    [InlineData("Đà Nẵng", "Hải Châu")]
    [InlineData("thanh pho da nang", "phuong hai chau")]
    [InlineData("TP. Đà Nẵng", "Phường Hải Châu")]
    public async Task Semantic_location_variants_match_the_same_catalog_area(string province, string district)
    {
        await using var db = Db();
        await Seed(db);
        (await SearchFindsCar(db, Start, Start.AddDays(1), province, district)).Should().BeTrue();
        (await SearchFindsCar(db, Start, Start.AddDays(1), "Ha Noi")).Should().BeFalse();
    }

    [Theory]
    [InlineData("Pending", true)]
    [InlineData("Approved", true)]
    [InlineData("DepositPaid", true)]
    [InlineData("Confirmed", true)]
    [InlineData("InProgress", true)]
    [InlineData("Returning", true)]
    [InlineData("Completed", false)]
    [InlineData("Rejected", false)]
    [InlineData("Cancelled", false)]
    public async Task Calendar_search_and_booking_validation_agree_on_blocking_statuses(string status, bool blocks)
    {
        await using var db = Db();
        await Seed(db);
        db.Bookings.Add(new() { Id = 1, VehicleId = 1, StartDate = Utc(Start), EndDate = Utc(Start.AddDays(1)), Status = status });
        await db.SaveChangesAsync();
        var calendar = await new VehicleCatalogRepository(db).GetVehicleBusyPeriodsAsync(1);
        calendar.Any(p => p.Type == "booking").Should().Be(blocks);
        (await new BookingRepository(db).HasOverlapAsync(1, Start, Start.AddDays(1))).Should().Be(blocks);
        (await SearchFindsCar(db, Start, Start.AddDays(1))).Should().Be(!blocks);
    }

    [Fact]
    public async Task Calendar_dates_are_Vietnam_dates_and_midnight_return_is_exclusive()
    {
        await using var db = Db();
        await Seed(db);
        var start = Start.Date.AddHours(1); // 18:00 UTC on the previous day.
        var end = Start.Date.AddDays(1);
        db.Bookings.Add(new() { Id = 1, VehicleId = 1, StartDate = Utc(start), EndDate = Utc(end), Status = "Confirmed" });
        await db.SaveChangesAsync();
        var day = DateOnly.FromDateTime(Start);
        var calendar = await new VehicleCatalogRepository(db).GetVehicleBusyPeriodsAsync(1);
        calendar.Should().ContainSingle();
        calendar[0].StartDate.Should().Be(day);
        calendar[0].EndDate.Should().Be(day);
        calendar[0].UnavailableUntil.Should().Be(Utc(end).AddHours(1));
        (await SearchFindsCar(db, end, end.AddDays(1))).Should().BeFalse();
        (await new BookingRepository(db).HasOverlapAsync(1, end, end.AddDays(1))).Should().BeTrue();
        (await SearchFindsCar(db, end.AddHours(1), end.AddDays(1))).Should().BeTrue();
        (await new BookingRepository(db).HasOverlapAsync(1, end.AddHours(1), end.AddDays(1))).Should().BeFalse();
    }

    [Fact]
    public async Task Owner_block_uses_local_dates_and_does_not_block_a_midnight_return()
    {
        await using var db = Db();
        await Seed(db);
        var blockedDay = DateOnly.FromDateTime(Start.AddDays(1));
        db.BlockedDates.Add(new() { Id = 1, VehicleId = 1, StartDate = blockedDay, EndDate = blockedDay });
        await db.SaveChangesAsync();
        var midnight = Start.Date.AddDays(1);
        (await SearchFindsCar(db, Utc(Start), Utc(midnight))).Should().BeTrue();
        (await new BookingRepository(db).HasOverlapAsync(1, Start, midnight)).Should().BeFalse();
        (await SearchFindsCar(db, Utc(midnight.AddHours(1)), Utc(midnight.AddHours(2)))).Should().BeFalse();
        (await new BookingRepository(db).HasOverlapAsync(1, midnight.AddHours(1), midnight.AddHours(2))).Should().BeTrue();
        (await new VehicleCatalogRepository(db).GetVehicleBusyPeriodsAsync(1)).Should()
            .ContainSingle(p => p.StartDate == blockedDay && p.EndDate == blockedDay);
    }

    [Fact]
    public async Task Existing_booking_can_be_excluded_but_owner_blocks_still_apply()
    {
        await using var db = Db();
        await Seed(db);
        db.Bookings.Add(new() { Id = 12, VehicleId = 1, StartDate = Utc(Start), EndDate = Utc(Start.AddDays(1)), Status = "Confirmed" });
        await db.SaveChangesAsync();
        var repo = new BookingRepository(db);
        (await repo.HasOverlapAsync(1, Start, Start.AddDays(1), 12)).Should().BeFalse();
        db.BlockedDates.Add(new() { VehicleId = 1, StartDate = DateOnly.FromDateTime(Start), EndDate = DateOnly.FromDateTime(Start) });
        await db.SaveChangesAsync();
        (await repo.HasOverlapAsync(1, Start, Start.AddDays(1), 12)).Should().BeTrue();
    }
}
