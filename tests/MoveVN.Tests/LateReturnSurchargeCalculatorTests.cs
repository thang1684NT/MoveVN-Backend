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
    public void DailyRateWithThreshold_ChargesWhole24HourDays()
    {
        var booking = Booking(DateTime.UtcNow);
        var term = Term(dailyRate: 200_000m, dayThresholdHours: 6);

        var result = LateReturnSurchargeCalculator.Calculate(booking, actualReturnAt: booking.EndDate.AddHours(13), term);

        result.Should().NotBeNull();
        result!.CalculationMethod.Should().Be("PerDayLate");
        result.Quantity.Should().Be(1m);
        result.Amount.Should().Be(200_000m);
    }

    [Fact]
    public void DailyRateWithThreshold_BelowThreshold_UsesHourlyRate()
    {
        var booking = Booking(DateTime.UtcNow);
        var term = Term(dailyRate: 200_000m, dayThresholdHours: 24);

        var result = LateReturnSurchargeCalculator.Calculate(booking, actualReturnAt: booking.EndDate.AddHours(1), term);

        result.Should().NotBeNull();
        result!.CalculationMethod.Should().Be("PerHour");
        result.UnitPrice.Should().Be(100_000m);
        result.Quantity.Should().Be(1m);
        result.Amount.Should().Be(100_000m);
    }

    [Theory]
    [InlineData(120)]
    [InlineData(60)]
    public void DailyRateWithThreshold_WithinGrace_DoesNotCharge(int lateMinutes)
    {
        var booking = Booking(DateTime.UtcNow);
        var term = Term(unitPrice: 40_000m, graceHours: 2, dayThresholdHours: 6, dailyRate: 150_000m);

        var result = LateReturnSurchargeCalculator.Calculate(booking, booking.EndDate.AddMinutes(lateMinutes), term);

        result.Should().BeNull();
    }

    [Theory]
    [InlineData(180, "PerHour", 1, 40_000)]
    [InlineData(300, "PerHour", 3, 120_000)]
    [InlineData(360, "PerHour", 4, 160_000)]
    [InlineData(361, "PerDayLate", 1, 150_000)]
    [InlineData(420, "PerDayLate", 1, 150_000)]
    [InlineData(780, "PerDayLate", 1, 150_000)]
    [InlineData(1440, "PerDayLate", 1, 150_000)]
    [InlineData(1441, "PerDayLate", 2, 300_000)]
    [InlineData(1500, "PerDayLate", 2, 300_000)]
    [InlineData(2880, "PerDayLate", 2, 300_000)]
    [InlineData(2881, "PerDayLate", 3, 450_000)]
    [InlineData(2940, "PerDayLate", 3, 450_000)]
    public void OwnerPolicy_UsesHourlyUntilThresholdThenWholeDays(
        int lateMinutes, string method, decimal quantity, decimal amount)
    {
        var booking = Booking(DateTime.UtcNow);
        var term = Term(unitPrice: 40_000m, graceHours: 2, dayThresholdHours: 6, dailyRate: 150_000m);

        var result = LateReturnSurchargeCalculator.Calculate(booking, booking.EndDate.AddMinutes(lateMinutes), term);

        result.Should().NotBeNull();
        result!.CalculationMethod.Should().Be(method);
        result.UnitPrice.Should().Be(method == "PerHour" ? 40_000m : 150_000m);
        result.Quantity.Should().Be(quantity);
        result.Amount.Should().Be(amount);
    }

    [Theory]
    [InlineData(4, "PerHour", 100_000)]
    [InlineData(8, "PerDayLate", 400_000)]
    [InlineData(25, "PerDayLate", 800_000)]
    public void CustomOwnerPolicy_UsesConfiguredThresholdAndRates(int lateHours, string method, decimal amount)
    {
        var booking = Booking(DateTime.UtcNow);
        var term = Term(unitPrice: 25_000m, dayThresholdHours: 4, dailyRate: 400_000m);

        var result = LateReturnSurchargeCalculator.Calculate(booking, booking.EndDate.AddHours(lateHours), term);

        result.Should().NotBeNull();
        result!.CalculationMethod.Should().Be(method);
        result.Amount.Should().Be(amount);
    }

    [Fact]
    public void MaxAmount_CapsTheCharge()
    {
        var booking = Booking(DateTime.UtcNow);
        var term = Term(dailyRate: 200_000m, dayThresholdHours: 1, maxAmount: 300_000m);

        var result = LateReturnSurchargeCalculator.Calculate(booking, actualReturnAt: booking.EndDate.AddHours(25), term);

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
