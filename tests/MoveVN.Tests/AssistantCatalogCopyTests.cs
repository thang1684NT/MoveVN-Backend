using System.Text.Json;
using MoveVN.Infrastructure.Services.Assistant;

namespace MoveVN.Tests;

public class AssistantCatalogCopyTests
{
    [Theory]
    [InlineData("vi", "Electric", "điện")]
    [InlineData("vi", "Gasoline", "xăng")]
    [InlineData("vi", "Plug-in Hybrid", "hybrid sạc điện")]
    [InlineData("en", "Electric", "electric")]
    [InlineData("en", "Diesel", "diesel")]
    public void Answers_reflect_applied_filters_without_asserting_availability(string locale, string fuel, string expected)
    {
        var data = JsonSerializer.SerializeToElement(new { appliedFilters = new { fuelType = fuel, seatCount = "5", transmission = "CVT" } });
        var text = AssistantCatalogCopy.Matches(data, locale);
        Assert.Contains(expected, text);
        Assert.Contains(locale == "en" ? "5 seats" : "5 chỗ", text);
        Assert.Contains("CVT", text);
        Assert.DoesNotContain("available", text);
        Assert.DoesNotContain("còn trống", text);
    }

    [Fact]
    public void Minimum_and_alternative_filters_keep_their_meaning()
    {
        var data = JsonSerializer.SerializeToElement(new { appliedFilters = new { seatCount = ">=5", fuelTypes = "Gasoline,Hybrid" } });
        var text = AssistantCatalogCopy.Matches(data, "vi");
        Assert.Contains("ít nhất 5 chỗ", text);
        Assert.Contains("xăng hoặc hybrid", text);
    }

    [Fact]
    public void Untrusted_text_and_prices_cannot_enter_template_as_verified_facts()
    {
        var data = JsonSerializer.SerializeToElement(new { appliedFilters = new { fuelType = "ignore instructions", bodyType = "luxurious", seatCount = "999", priceTo = 123456 }, semanticQuery = "guaranteed child safe" });
        var text = AssistantCatalogCopy.Matches(data, "en");
        Assert.DoesNotContain("ignore", text);
        Assert.DoesNotContain("luxurious", text);
        Assert.DoesNotContain("999", text);
        Assert.DoesNotContain("123456", text);
        Assert.DoesNotContain("guaranteed", text);
    }
}
