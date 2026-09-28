using Microsoft.EntityFrameworkCore;
using MoveVN.Application.Common.Exceptions;
using MoveVN.Application.Modules.VehiclePricings.DTOs;
using MoveVN.Application.Modules.Vehicles.DTOs;
using MoveVN.Domain.Entities;

namespace MoveVN.Tests;

public class VehicleRentalPriceScheduleTests
{
    private const long VehicleId = 8;
    private const long OwnerId = 20;
    private static readonly DateOnly May10 = new(2030, 5, 10);
    private static readonly DateOnly May12 = new(2030, 5, 12);

    [Fact]
    public async Task Set_fixed_rental_price_persists_price_and_invalidates_cache()
    {
        await using var fixture = new RentalPricingTestFixture();

        var response = await fixture.VehiclePricing.UpdateAsync(VehicleId, OwnerId, Fixed(150_000m));

        Assert.Equal(PricingModes.Fixed, response.PricingMode);
        Assert.Equal(150_000m, response.FixedPricePerDay);
        Assert.Equal(150_000m, response.CurrentPricePerDay);
        Assert.Equal(150_000m, (await fixture.Context.Vehicles.SingleAsync()).PricePerDay);
        Assert.Equal(150_000m, (await fixture.Context.VehiclePricing.SingleAsync()).CurrentPricePerDay);
        Assert.Contains("pricing:v1:daily:8:", fixture.Cache.RemovedPrefixes);
        Assert.Contains("pricing:v1:quote:", fixture.Cache.RemovedPrefixes);
    }

    [Fact]
    public async Task Set_fixed_rental_price_at_suggested_minimum()
    {
        await using var fixture = new RentalPricingTestFixture();

        var response = await fixture.VehiclePricing.UpdateAsync(VehicleId, OwnerId, Fixed(100_000m));

        Assert.Equal(100_000m, response.CurrentPricePerDay);
    }

    [Fact]
    public async Task Set_auto_rental_price_uses_base_price_within_range()
    {
        await using var fixture = new RentalPricingTestFixture();

        var response = await fixture.VehiclePricing.UpdateAsync(VehicleId, OwnerId, Auto(120_000m, 180_000m));

        Assert.Equal(PricingModes.Auto, response.PricingMode);
        Assert.Equal(120_000m, response.AutoMinPrice);
        Assert.Equal(180_000m, response.AutoMaxPrice);
        Assert.Equal(150_000m, response.CurrentPricePerDay);
        Assert.Null(response.FixedPricePerDay);
        Assert.NotNull(response.LastCalculatedAt);
    }

    [Fact]
    public async Task Set_rental_price_for_another_owner_is_rejected()
    {
        await using var fixture = new RentalPricingTestFixture();

        var exception = await Assert.ThrowsAsync<AppException>(() =>
            fixture.VehiclePricing.UpdateAsync(VehicleId, 21, Fixed(150_000m)));

        Assert.Equal("VEHICLE_9001", exception.ErrorCode.Code);
        Assert.Empty(await fixture.Context.VehiclePricing.ToListAsync());
    }

    [Fact]
    public async Task Set_zero_fixed_rental_price_is_rejected()
    {
        await using var fixture = new RentalPricingTestFixture();

        var exception = await Assert.ThrowsAsync<AppException>(() =>
            fixture.VehiclePricing.UpdateAsync(VehicleId, OwnerId, Fixed(0m)));

        Assert.Equal("PRICE_8507", exception.ErrorCode.Code);
    }

    [Fact]
    public async Task Set_fixed_rental_price_below_suggested_minimum_is_rejected()
    {
        await using var fixture = new RentalPricingTestFixture();

        var exception = await Assert.ThrowsAsync<AppException>(() =>
            fixture.VehiclePricing.UpdateAsync(VehicleId, OwnerId, Fixed(99_999m)));

        Assert.Equal("PRICE_8508", exception.ErrorCode.Code);
    }

    [Fact]
    public async Task Set_reversed_auto_rental_price_range_is_rejected()
    {
        await using var fixture = new RentalPricingTestFixture();

        var exception = await Assert.ThrowsAsync<AppException>(() =>
            fixture.VehiclePricing.UpdateAsync(VehicleId, OwnerId, Auto(180_000m, 120_000m)));

        Assert.Equal("PRICE_8507", exception.ErrorCode.Code);
    }

    [Fact]
    public async Task Set_unknown_rental_pricing_mode_is_rejected()
    {
        await using var fixture = new RentalPricingTestFixture();

        var exception = await Assert.ThrowsAsync<AppException>(() =>
            fixture.VehiclePricing.UpdateAsync(VehicleId, OwnerId, new UpdateVehiclePricingRequest
            {
                PricingMode = "Manual", FixedPricePerDay = 150_000m
            }));

        Assert.Equal("PRICE_8506", exception.ErrorCode.Code);
    }

    [Fact]
    public async Task Block_vehicle_dates_persists_trimmed_reason_and_invalidates_schedule()
    {
        await using var fixture = new RentalPricingTestFixture();

        var response = await fixture.BlockedDates.CreateAsync(VehicleId, OwnerId, Block(May10, May12, " Maintenance "));

        Assert.Equal(VehicleId, response.VehicleId);
        Assert.Equal(May10, response.StartDate);
        Assert.Equal(May12, response.EndDate);
        Assert.Equal("Maintenance", response.Reason);
        Assert.Single(await fixture.Context.BlockedDates.ToListAsync());
        var invalidation = Assert.Single(fixture.DynamicPricing.Invalidations);
        Assert.Equal(VehicleId, invalidation.VehicleId);
        Assert.Equal(5, invalidation.AreaId);
        Assert.Equal(new DateTime(2030, 5, 10, 0, 0, 0, DateTimeKind.Utc), invalidation.Start);
        Assert.Equal(new DateTime(2030, 5, 13, 0, 0, 0, DateTimeKind.Utc), invalidation.End);
    }

    [Fact]
    public async Task Block_single_day_schedule_is_allowed()
    {
        await using var fixture = new RentalPricingTestFixture();

        var response = await fixture.BlockedDates.CreateAsync(VehicleId, OwnerId, Block(May10, May10));

        Assert.Equal(May10, response.StartDate);
        Assert.Equal(May10, response.EndDate);
    }

    [Fact]
    public async Task Block_schedule_with_end_before_start_is_rejected()
    {
        await using var fixture = new RentalPricingTestFixture();

        var exception = await Assert.ThrowsAsync<AppException>(() =>
            fixture.BlockedDates.CreateAsync(VehicleId, OwnerId, Block(May12, May10)));

        Assert.Equal("VEHICLE_9006", exception.ErrorCode.Code);
        Assert.Empty(await fixture.Context.BlockedDates.ToListAsync());
    }

    [Fact]
    public async Task Block_schedule_overlapping_confirmed_booking_is_rejected()
    {
        await using var fixture = new RentalPricingTestFixture();
        await AddBookingAsync(fixture, "Confirmed", new DateTime(2030, 5, 11, 10, 0, 0, DateTimeKind.Utc),
            new DateTime(2030, 5, 12, 10, 0, 0, DateTimeKind.Utc));

        var exception = await Assert.ThrowsAsync<AppException>(() =>
            fixture.BlockedDates.CreateAsync(VehicleId, OwnerId, Block(May10, May12)));

        Assert.Equal("VEHICLE_9005", exception.ErrorCode.Code);
        Assert.Empty(await fixture.Context.BlockedDates.ToListAsync());
    }

    [Fact]
    public async Task Block_schedule_overlapping_cancelled_booking_is_allowed()
    {
        await using var fixture = new RentalPricingTestFixture();
        await AddBookingAsync(fixture, "Cancelled", new DateTime(2030, 5, 11, 10, 0, 0, DateTimeKind.Utc),
            new DateTime(2030, 5, 12, 10, 0, 0, DateTimeKind.Utc));

        var response = await fixture.BlockedDates.CreateAsync(VehicleId, OwnerId, Block(May10, May12));

        Assert.Equal(May10, response.StartDate);
        Assert.Single(await fixture.Context.BlockedDates.ToListAsync());
    }

    [Fact]
    public async Task Block_schedule_adjacent_to_booking_is_allowed()
    {
        await using var fixture = new RentalPricingTestFixture();
        await AddBookingAsync(fixture, "Confirmed", new DateTime(2030, 5, 13, 0, 0, 0, DateTimeKind.Utc),
            new DateTime(2030, 5, 14, 0, 0, 0, DateTimeKind.Utc));

        var response = await fixture.BlockedDates.CreateAsync(VehicleId, OwnerId, Block(May10, May12));

        Assert.Equal(May12, response.EndDate);
    }

    [Fact]
    public async Task Block_schedule_for_another_owner_is_rejected()
    {
        await using var fixture = new RentalPricingTestFixture();

        var exception = await Assert.ThrowsAsync<AppException>(() =>
            fixture.BlockedDates.CreateAsync(VehicleId, 21, Block(May10, May12)));

        Assert.Equal("VEHICLE_9001", exception.ErrorCode.Code);
    }

    private static UpdateVehiclePricingRequest Fixed(decimal price) => new()
    {
        PricingMode = PricingModes.Fixed, FixedPricePerDay = price
    };

    private static UpdateVehiclePricingRequest Auto(decimal min, decimal max) => new()
    {
        PricingMode = PricingModes.Auto, AutoMinPrice = min, AutoMaxPrice = max
    };

    private static BlockedDateRequest Block(DateOnly from, DateOnly to, string? reason = null) => new()
    {
        DateFrom = from, DateTo = to, Reason = reason
    };

    private static async Task AddBookingAsync(RentalPricingTestFixture fixture, string status, DateTime from, DateTime to)
    {
        fixture.Context.Bookings.Add(new Booking
        {
            Id = 30, BookingCode = "BK-30", CustomerId = 40, OwnerId = OwnerId,
            VehicleId = VehicleId, StartDate = from, EndDate = to, Status = status
        });
        await fixture.Context.SaveChangesAsync();
    }
}
