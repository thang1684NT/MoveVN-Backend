using System.Text.Json;
using MoveVN.Infrastructure.Services.Assistant;

namespace MoveVN.Tests;

public class AssistantVehicleOverviewTests
{
    [Theory]
    [InlineData("vi", "Số chỗ: 7", "Lịch trống chưa được kiểm tra")]
    [InlineData("en", "Seats: 7", "Availability has not been checked")]
    public void Overview_uses_catalog_specs_without_claiming_availability(string locale, string seats, string availability)
    {
        var data = JsonSerializer.SerializeToElement(new { id = 42, brandName = "Toyota", modelName = "Innova", seatCount = 7,
            year = 2024, transmission = "Automatic", fuelType = "Gasoline", features = new[] { "Camera 360", "ABS" }, pricePerDay = 800000 });
        var result = AssistantVehicleOverview.Render(data, locale)!;
        Assert.Contains("Toyota Innova", result); Assert.Contains(seats, result);
        Assert.Contains("Camera 360", result); Assert.Contains(availability, result);
    }

    [Fact]
    public void Overview_tolerates_missing_optional_specs()
    {
        var result = AssistantVehicleOverview.Render(JsonSerializer.SerializeToElement(new { id = 42, seatCount = (int?)null, year = 0 }), "vi");
        Assert.NotNull(result); Assert.DoesNotContain("Số chỗ", result);
    }
}
