using System.Text.Json;
using FluentAssertions;
using MoveVN.Application.Modules.Assistant;
using MoveVN.Infrastructure.Services.Assistant;

namespace MoveVN.Tests;

public sealed class AssistantNarrativeRegressionTests
{
    [Fact]
    public void A_valid_policy_source_does_not_make_a_failed_catalog_empty()
    {
        var source = new AssistantSource(1, 1, "Điều kiện thuê", "dieu-kien", "Giấy phép hợp lệ.");
        var fact = new AssistantToolResult("vehicles.search", JsonSerializer.SerializeToElement(new { lookupStatus = "unavailable", items = Array.Empty<object>() }));
        var answer = AssistantBusinessNarrativeGuard.Apply(new("Hiện không tìm thấy xe 7 chỗ nào cho ngày mai. Bạn cần giấy phép hợp lệ.", [source], [fact], []));
        answer.Outcome.Should().Be("partial");
        answer.Content.Should().Contain("gián đoạn").And.NotContain("không tìm thấy");
        answer.Sources.Should().ContainSingle();
    }
    [Theory]
    [InlineData("Xe có phím điều khiển trên vô lăng và phiên bản số tự động.")]
    [InlineData("Bạn muốn tìm xe ở Hoàn Kiếm hay khu vực khác?")]
    [InlineData("Xe hoàn toàn sử dụng động cơ điện.")]
    public void Vehicle_technology_and_place_names_do_not_become_policy_claims(string text) =>
        AssistantEvidenceGuard.NeedsVerification(text).Should().BeFalse();

    [Theory]
    [InlineData("Phí hủy đơn là 500.000 đồng.")]
    [InlineData("Cần giấy phép lái xe hợp lệ.")]
    [InlineData("Bạn được hoàn tiền cọc.")]
    [InlineData("Cancellation fees and required documents.")]
    public void Actual_policy_claims_still_require_verification(string text) =>
        AssistantEvidenceGuard.NeedsVerification(text).Should().BeTrue();

    [Theory]
    [InlineData("Hệ thống chưa xác nhận thanh toán thành công. Bạn kiểm tra trạng thái trong đơn nhé.")]
    [InlineData("Bạn chưa thanh toán thành công; thanh toán vẫn đang chờ xác minh.")]
    [InlineData("Mình chưa đặt xe thành công. Bạn cần kiểm tra và xác nhận yêu cầu.")]
    [InlineData("Mình chưa hủy đơn thành công. Yêu cầu vẫn cần xác nhận.")]
    [InlineData("Bạn đã thanh toán thành công chưa?")]
    [InlineData("Bạn sẽ nhận thông báo khi thanh toán thành công.")]
    [InlineData("Nếu bạn đã thanh toán thành công, hãy kiểm tra trạng thái trong đơn.")]
    public void Negative_or_question_sentences_are_not_success_assertions(string content)
    {
        var answer = new AssistantAnswer(content, [], [], []);
        AssistantBusinessNarrativeGuard.Apply(answer).Should().Be(answer);
    }

    [Theory]
    [InlineData("Chưa có kết quả trước đó, nhưng hiện tại bạn đã thanh toán thành công.")]
    [InlineData("Chưa thanh toán thành công. Tuy nhiên, thanh toán thành công rồi nhé.")]
    [InlineData("Bạn đã thanh toán thành công, đúng không?")]
    [InlineData("✅ Thanh toán thành công!")]
    public void A_negative_clause_does_not_hide_an_unsupported_positive_assertion(string content) =>
        AssistantBusinessNarrativeGuard.Apply(new(content, [], [], [])).Outcome.Should().Be("partial");

    [Theory]
    [InlineData("{\"status\":\"Pending\",\"previousAttempt\":{\"status\":\"Paid\"}}")]
    [InlineData("{\"status\":{\"isConfirmed\":false,\"status\":\"Confirmed\"}}")]
    [InlineData("{\"status\":\"Pending\",\"items\":[{\"isConfirmed\":true}]}")]
    public void Historical_or_contradictory_payment_data_is_not_proof(string json)
    {
        var fact = new AssistantToolResult("payments.status", JsonSerializer.Deserialize<JsonElement>(json));
        AssistantBusinessNarrativeGuard.Apply(new("Bạn đã thanh toán thành công.", [], [fact], [])).Outcome.Should().Be("partial");
    }

    [Theory]
    [InlineData("{\"bookingId\":71,\"status\":{\"isConfirmed\":true,\"message\":\"Confirmed\"}}")]
    [InlineData("{\"isConfirmed\":true,\"status\":\"Confirmed\"}")]
    [InlineData("{\"status\":\"Paid\"}")]
    public void Only_the_current_authoritative_payment_result_can_support_success(string json)
    {
        var fact = new AssistantToolResult("payments.status", JsonSerializer.Deserialize<JsonElement>(json));
        var answer = new AssistantAnswer("Bạn đã thanh toán thành công.", [], [fact], []);
        AssistantBusinessNarrativeGuard.Apply(answer).Should().Be(answer);
    }

    [Fact]
    public void A_cancelled_historical_child_does_not_prove_current_booking_cancelled()
    {
        var fact = new AssistantToolResult("bookings.detail", JsonSerializer.SerializeToElement(new {
            id = 71, status = "Pending", history = new[] { new { status = "Cancelled" } } }));
        AssistantBusinessNarrativeGuard.Apply(new("Đã hủy đơn thành công.", [], [fact], [])).Outcome.Should().Be("partial");
    }

    [Theory]
    [InlineData("Xe đi được khoảng 300‑350 km sau mỗi lần sạc đầy.")]
    [InlineData("Công suất 300 kW, pin 123 kWh.")]
    [InlineData("Xe 9 chỗ ngồi.")]
    public void Vehicle_name_and_old_prices_do_not_authorize_guessed_specifications(string content)
    {
        var fact = new AssistantToolResult("vehicles.detail", JsonSerializer.SerializeToElement(new { id = 33, modelName = "VF 9", seatCount = 7, pricePerDay = 350, features = new[] { "Camera 360", "ABS" } }));
        var result = AssistantBusinessNarrativeGuard.Apply(new(content, [], [fact], []));
        result.Outcome.Should().Be("partial");
        result.Content.Should().Contain("chưa có thông số");
        result.Cards.Should().ContainSingle();
    }

    [Theory]
    [InlineData("Xe 7 chỗ, camera 360 độ.")]
    [InlineData("Theo thông số niêm yết, xe đi được 450 km mỗi lần sạc.")]
    public void Current_catalog_specs_remain_displayable(string content)
    {
        var fact = new AssistantToolResult("vehicles.detail", JsonSerializer.SerializeToElement(new { id = 33, seatCount = 7, description = "Quãng đường niêm yết 450 km", features = new[] { "Camera 360" } }));
        var answer = new AssistantAnswer(content, [], [fact], []);
        AssistantBusinessNarrativeGuard.Apply(answer).Should().Be(answer);
    }
}
