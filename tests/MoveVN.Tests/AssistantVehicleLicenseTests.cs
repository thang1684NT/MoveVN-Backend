using System.Text.Json;
using MoveVN.Application.Modules.Assistant;
using MoveVN.Infrastructure.Services.Assistant;

namespace MoveVN.Tests;

public sealed class AssistantVehicleLicenseTests
{
    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public async Task Known_vehicle_question_reads_one_detail_and_preserves_the_trip_after_a_policy_question(bool selected)
    {
        var state = new ConversationState { SelectedVehicle = selected ? new(42, "VinFast VF 3") : null,
            FocusVehicleId = selected ? 77 : 42, LastIntent = "POLICY_QUERY",
            BookingProgress = new() { VehicleId = 42, PickupDate = "2026-12-17", PickupTime = "08:00",
                ReturnDate = "2026-12-18", ReturnTime = "08:00", PickupMode = "delivery", PickupAddress = "43 Tiểu La" } };
        var before = JsonSerializer.Serialize(state, AgentJson.Options);
        var tools = new DetailTools();
        var answer = await AssistantVehicleLicense.TryAnswerAsync(state, "xe này yêu cầu GPLX gì", tools, 12, "vi", default);
        Assert.Equal("VEHICLE_LICENSE_REQUIRED", answer!.ReasonCode);
        Assert.Equal(1, tools.Calls);
        Assert.Equal(42, tools.VehicleId);
        Assert.Equal(12, tools.UserId);
        Assert.Equal(before, JsonSerializer.Serialize(state, AgentJson.Options));
    }

    [Theory]
    [InlineData(false, "xe này cần bằng gì")]
    [InlineData(true, "Xe này cần bằng gì và giao xe ở 43 Tiểu La")]
    [InlineData(true, "Xe này cần bằng gì, tôi có bằng nước ngoài")]
    [InlineData(true, "Tôi muốn giao xe")]
    public async Task Unknown_vehicle_and_other_requests_do_not_call_a_tool(bool known, string text)
    {
        var tools = new DetailTools();
        var state = new ConversationState { FocusVehicleId = known ? 42 : null };
        Assert.Null(await AssistantVehicleLicense.TryAnswerAsync(state, text, tools, 12, "vi", default));
        Assert.Equal(0, tools.Calls);
    }

    private sealed class DetailTools : IAssistantTools
    {
        public int Calls { get; private set; }
        public long VehicleId { get; private set; }
        public long UserId { get; private set; }
        public Task<AssistantToolResult> ExecuteAsync(long userId, AssistantToolCall call, CancellationToken ct)
        {
            Assert.Equal("vehicles.detail", call.Name);
            Assert.Single(call.Arguments.EnumerateObject());
            UserId = userId;
            VehicleId = call.Arguments.GetProperty("id").GetInt64();
            Calls++;
            return Task.FromResult(new AssistantToolResult(call.Name, JsonSerializer.SerializeToElement(new {
                id = VehicleId, brandName = "VinFast", modelName = "VF 3", requiredLicenseClassCode = "B"
            })));
        }
    }

    [Theory]
    [InlineData("thuê xe này cần gplx hạng gì")]
    [InlineData("thuê xe này cần hạng bằng gì")]
    [InlineData("hạng gplx cần để thuê xe này")]
    [InlineData("thuê xe này cần hạng gplx gì")]
    [InlineData("Xe này cần bằng hạng nào?")]
    [InlineData("Xe đang chọn yêu cầu giấy phép lái xe hạng gì?")]
    [InlineData("Cần GPLX hạng gì?")]
    [InlineData("xe này cần bằng gì")]
    [InlineData("thuê xe này cần bằng lái gì")]
    [InlineData("xe này yêu cầu GPLX gì")]
    [InlineData("Xe này cần giấy phép lái xe nào?")]
    [InlineData("What driving license class is required for this car?")]
    [InlineData("Which licence category do I need for this vehicle?")]
    public void Vehicle_class_questions_use_the_catalog_route(string content)
        => Assert.True(AssistantVehicleLicense.IsQuestion(content));

    [Theory]
    [InlineData("Thuê xe cần giấy tờ gì?")]
    [InlineData("Tôi có GPLX B1 thuê xe này được không?")]
    [InlineData("Xe này cần GPLX hạng gì và cần cọc bao nhiêu?")]
    [InlineData("Xe này cần GPLX hạng gì? Tôi muốn giao xe ở 43 Tiểu La")]
    [InlineData("What foreign licence class is required for this car?")]
    [InlineData("I have an international licence, what class is required for this car?")]
    [InlineData("GPLX nước ngoài hạng gì thuê xe này được?")]
    [InlineData("GPLX hết hạn cần hạng gì để lái xe này?")]
    [InlineData("Thuê Fortuner cần GPLX hạng gì?")]
    [InlineData("VF3 cần bằng hạng gì?")]
    [InlineData("Tôi muốn giao xe")]
    [InlineData("43 tiểu la, hòa cường, Đà Nẵng")]
    [InlineData("Tôi muốn thuê xe này 8 giờ ngày 17/12 trả 8 giờ ngày 18/12")]
    [InlineData("Cho tôi biết thêm về xe này")]
    [InlineData("Xe này cần bằng gì, tôi có bằng nước ngoài")]
    [InlineData("Xe này cần bằng lái gì? Bằng của tôi hết hạn rồi")]
    [InlineData("Xe này cần bằng gì và giao xe ở 43 Tiểu La")]
    [InlineData("Xe này cần bằng gì, phải cọc bao nhiêu?")]
    [InlineData("Xe này không cần bằng gì phải không?")]
    [InlineData("Xe này làm bằng gì?")]
    public void Other_requests_and_personal_eligibility_keep_the_full_flow(string content)
        => Assert.False(AssistantVehicleLicense.IsQuestion(content));

    [Theory]
    [InlineData("A1", "vi")]
    [InlineData("B", "vi")]
    [InlineData("B1", "vi")]
    [InlineData("D1", "en")]
    public void Answer_uses_the_exact_catalog_class_without_guessing_compatibility(string code, string locale)
    {
        var fact = new AssistantToolResult("vehicles.detail", JsonSerializer.SerializeToElement(new {
            id = 42, brandName = "VinFast", modelName = "VF 3", requiredLicenseClassCode = code
        }));
        var answer = AssistantVehicleLicense.Render(fact, locale)!;
        Assert.Equal("VEHICLE_LICENSE_REQUIRED", answer.ReasonCode);
        Assert.Equal("answered", answer.Outcome);
        Assert.Contains(code, answer.Content);
        Assert.Contains("VinFast VF 3", answer.Content);
        Assert.True(answer.PolicyVerified);
        Assert.Equal(fact, Assert.Single(answer.BusinessEvidence));
        Assert.Equal(fact, Assert.Single(answer.Cards));
        Assert.Empty(answer.Sources);
        Assert.Empty(answer.Actions);
        Assert.Equal(answer, AssistantBusinessNarrativeGuard.Apply(answer));
        Assert.Null(answer.SelectedVehicle);
        Assert.Null(answer.RentalPeriod);
    }

    [Theory]
    [InlineData("null", "vi")]
    [InlineData("\"\"", "vi")]
    [InlineData("\"   \"", "en")]
    [InlineData("3", "vi")]
    public void Missing_class_is_explicitly_unknown_and_never_inferred_from_the_model(string json, string locale)
    {
        using var data = JsonDocument.Parse("{\"id\":42,\"brandName\":\"VinFast\",\"modelName\":\"VF 3\",\"requiredLicenseClassCode\":" + json + "}");
        var answer = AssistantVehicleLicense.Render(new("vehicles.detail", data.RootElement), locale)!;
        Assert.Equal("VEHICLE_LICENSE_UNSPECIFIED", answer.ReasonCode);
        Assert.Equal("clarification", answer.Outcome);
        Assert.Contains(locale == "en" ? "does not specify" : "chưa có hạng GPLX", answer.Content);
        Assert.DoesNotContain("B1", answer.Content);
        Assert.Empty(answer.Actions);
        Assert.Equal(answer, AssistantBusinessNarrativeGuard.Apply(answer));
    }

    [Theory]
    [InlineData("{}")]
    [InlineData("{\"id\":0}")]
    [InlineData("{\"id\":\"42\"}")]
    [InlineData("{\"id\":42.5}")]
    [InlineData("{\"id\":42,\"lookupStatus\":\"unavailable\",\"requiredLicenseClassCode\":\"B\"}")]
    [InlineData("[]")]
    public void An_unavailable_or_invalid_detail_cannot_authorize_a_class_answer(string json)
    {
        using var data = JsonDocument.Parse(json);
        Assert.Null(AssistantVehicleLicense.Render(new("vehicles.detail", data.RootElement), "vi"));
    }
}
