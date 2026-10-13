using FluentAssertions;
using MoveVN.Application.Modules.Bookings.Services;

namespace MoveVN.Tests;

public class BookingDiscountTierTests
{
    [Theory]
    [InlineData(2, 0)]
    [InlineData(3, 5)]
    [InlineData(4, 5)]
    [InlineData(5, 10)]
    [InlineData(6, 10)]
    [InlineData(7, 15)]
    [InlineData(29, 15)]
    [InlineData(30, 25)]
    public void GetDiscountPercent_MapsRentalDaysToTier(int totalDays, int expectedPercent)
    {
        BookingService.GetDiscountPercent(totalDays).Should().Be(expectedPercent);
    }
}