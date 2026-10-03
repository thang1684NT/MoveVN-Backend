using FluentAssertions;
using MoveVN.Application.Modules.Bookings.Services;
using MoveVN.Domain.Entities;
using Xunit;

namespace MoveVN.Tests;

public class LateReturnSurchargeCalculatorTests
{
    private const long BookingId = 51;
    private const long VehicleId = 91;

    private static Booking Booking(DateTime endDate)
        => new()
        {
            Id = BookingId,
            BookingCode = "BK-LATE",
            CustomerId = 461,
            OwnerId = 462,
            VehicleId = VehicleId,
            EndDate = endDate,
        };

    private static BookingSurchargeTerm Term(
        decimal unitPrice = 100_000m,
        string calculationMethod = "PerHour",
        decimal? graceHours = null,
        decimal? dayThresholdHours = null,
        decimal? dailyRate = null,
        decimal? maxAmount = null)
        => new()
        {
            Id = 1,
            BookingId = BookingId,
            VehicleId = VehicleId,
            FeeType = "LateReturn",
            Name = "Phí trả xe trễ",
            CalculationMethod = calculationMethod,
            UnitPrice = unitPrice,
            LateGraceHours = graceHours,
            LateDayThresholdHours = dayThresholdHours,
            LateDailyRate = dailyRate,
            MaxAmount = maxAmount,
        };

    [Fact]
    public void OnTimeReturn_ReturnsNull()
    {
        var booking = Booking(DateTime.UtcNow);

        var result = LateReturnSurchargeCalculator.Calculate(booking, actualReturnAt: booking.EndDate.AddMinutes(-10), Term());

        result.Should().BeNull();
    }

    [Fact]
    public void WithinGracePeriod_ReturnsNull()
    {
        var booking = Booking(DateTime.UtcNow);

        var result = LateReturnSurchargeCalculator.Calculate(booking, actualReturnAt: booking.EndDate.AddMinutes(30), Term(graceHours: 1));

        result.Should().BeNull();
    }

    [Fact]
    public void PerHourMethod_ChargesExcessHoursAboveGrace()
    {
        var booking = Booking(DateTime.UtcNow);
        var term = Term(unitPrice: 50_000m, calculationMethod: "PerHour", graceHours: 2);

        var result = LateReturnSurchargeCalculator.Calculate(booking, actualReturnAt: booking.EndDate.AddHours(3.5), term);

        result.Should().NotBeNull();
        result!.CalculationMethod.Should().Be("PerHour");
        result.UnitPrice.Should().Be(50_000m);
        result.Quantity.Should().Be(1.5m);
        result.Amount.Should().Be(75_000m);
    }

    [Fact]
    public void DailyRateWithThreshold_ChargesFullDayPerThresholdBlock()
    {
        var booking = Booking(DateTime.UtcNow);
        var term = Term(dailyRate: 200_000m, dayThresholdHours: 6);

        var result = LateReturnSurchargeCalculator.Calculate(booking, actualReturnAt: booking.EndDate.AddHours(13), term);

        result.Should().NotBeNull();
        result!.CalculationMethod.Should().Be("PerDayLate");
        result.Quantity.Should().Be(3m);
        result.Amount.Should().Be(600_000m);
    }

    [Fact]
    public void DailyRateWithThreshold_ChargesAtLeastOneDay()
    {
        var booking = Booking(DateTime.UtcNow);
        var term = Term(dailyRate: 200_000m, dayThresholdHours: 24);

        var result = LateReturnSurchargeCalculator.Calculate(booking, actualReturnAt: booking.EndDate.AddHours(1), term);

        result.Should().NotBeNull();
        result!.Quantity.Should().Be(1m);
        result.Amount.Should().Be(200_000m);
    }

    [Fact]
    public void MaxAmount_CapsTheCharge()
    {
        var booking = Booking(DateTime.UtcNow);
        var term = Term(dailyRate: 200_000m, dayThresholdHours: 1, maxAmount: 300_000m);

        var result = LateReturnSurchargeCalculator.Calculate(booking, actualReturnAt: booking.EndDate.AddHours(4), term);

        result.Should().NotBeNull();
        result!.Amount.Should().Be(300_000m);
    }

    [Fact]
    public void PerDayFallback_ChargesWholeDays()
    {
        var booking = Booking(DateTime.UtcNow);
        var term = Term(unitPrice: 150_000m, calculationMethod: "PerDay");

        var result = LateReturnSurchargeCalculator.Calculate(booking, actualReturnAt: booking.EndDate.AddHours(50), term);

        result.Should().NotBeNull();
        result!.CalculationMethod.Should().Be("PerDay");
        result.Quantity.Should().Be(3m);
        result.Amount.Should().Be(450_000m);
    }
}