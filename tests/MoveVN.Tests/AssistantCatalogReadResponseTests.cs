using System.Text.Json;
using System.Text.Json.Nodes;
using MoveVN.Application.Modules.Assistant;
using MoveVN.Infrastructure.Services.Assistant;

namespace MoveVN.Tests;

public class AssistantCatalogReadResponseTests
{
    [Theory]
    [InlineData("Tìm xe 7 chỗ số tự động ở Đà Nẵng, ngân sách tối đa 1 triệu mỗi ngày", true)]
    [InlineData("Chỉ lấy xe 7 chỗ, giữ nguyên khu vực", true)]
    [InlineData("Tôi muốn xe rộng rãi, thoải mái cho gia đình và nhiều hành lý", true)]
    [InlineData("Find a car in Da Nang from 2026-12-10 to 2026-12-12", true)]
    [InlineData("Tìm xe và thuê xe cần giấy tờ gì?", false)]
    [InlineData("Tìm xe, tiền cọc bao nhiêu?", false)]
    [InlineData("Find a car and explain your insurance policy", false)]
    [InlineData("Find a car; what licence do I need?", false)]
    [InlineData("Find a car and book it for me", false)]
    [InlineData("Tìm xe rồi đặt giúp tôi", false)]
    [InlineData("Tìm xe và cho tôi xem đánh giá", false)]
    [InlineData("Find a car and compare the two options", false)]
    [InlineData("Tìm xe có chương trình khuyến mãi gì không?", false)]
    [InlineData("Tìm xe và xem đơn của tôi", false)]
    [InlineData("Tìm xe và cho biết thuê xe cần gì", false)]
    [InlineData("Find a car and tell me what do I need to rent", false)]
    public void Only_catalog_requests_skip_the_second_model_call(string message, bool expected)
        => Assert.Equal(expected, AssistantCatalogReadResponse.IsSearchOnly(message));

    [Theory]
    [InlineData(false, false, "vi")]
    [InlineData(false, true, "vi")]
    [InlineData(true, false, "vi")]
    [InlineData(true, true, "vi")]
    [InlineData(false, false, "en")]
    [InlineData(false, true, "en")]
    [InlineData(true, false, "en")]
    [InlineData(true, true, "en")]
    public void Trusted_catalog_copy_needs_no_grounding_repair_and_does_not_assume_availability(bool empty, bool dated, string locale)
    {
        var data = JsonSerializer.SerializeToElement(new { items = empty ? Array.Empty<object>() : [new { id = 12, pricePerDay = 800000, seatCount = 7 }],
            lookupStatus = empty ? "empty" : "success", availabilityChecked = dated });
        var result = new ToolEnvelope(true, empty ? "empty" : "ok", data, new(), [], []);
        var content = AssistantCatalogReadResponse.Content(result, locale)!;
        var facts = GroundingRenderer.Facts([new("read", "vehicles.search", JsonSerializer.SerializeToElement(new { }), result)]);
        Assert.False(GroundingRenderer.Render(content, facts).Rejected);
        Assert.False(AssistantEvidenceGuard.NeedsVerification(content));
        Assert.DoesNotContain("800", content);
        Assert.DoesNotContain("7", content);
        if (!empty) Assert.DoesNotContain("available", content, StringComparison.OrdinalIgnoreCase);
    }

    [Fact]
    public void Relaxation_is_not_presented_as_an_exact_match_and_unknown_status_is_not_rendered()
    {
        var data = JsonSerializer.SerializeToElement(new { items = new[] { new { id = 12 } }, lookupStatus = "success", availabilityChecked = false });
        var result = new ToolEnvelope(true, "partial", data, new JsonObject { ["dailyPriceTo"] = 1200000 },
            [new { changed = "dailyPriceTo", from = 1000000, to = 1200000 }], ["dailyPriceTo"]);
        Assert.Contains("mở rộng", AssistantCatalogReadResponse.Content(result, "vi"));
        Assert.Contains("broadening", AssistantCatalogReadResponse.Content(result, "en"));
        Assert.Null(AssistantCatalogReadResponse.Content(result with { Data = JsonSerializer.SerializeToElement(new { items = new[] { new { id = 12 } }, lookupStatus = "unavailable", availabilityChecked = false }) }, "vi"));
    }
}
