using System.Text.Json;
using MoveVN.Application.Modules.Assistant;
using MoveVN.Infrastructure.Services.Assistant;

namespace MoveVN.Tests;

public class AssistantBookingContinuationTests
{
    private static ConversationState State(string name = "Lexus NX") => new() {
        FocusVehicleId = 42, ShownVehicles = [new(1, 42, 1000000, name)]
    };

    [Theory]
    [InlineData("Lexus NX")]
    [InlineData("Toyota Vios")]
    [InlineData("VinFast VF 9")]
    [InlineData("BMW 320i")]
    [InlineData("Honda Air Blade")]
    public void Booking_works_for_any_selected_catalog_vehicle(string name)
    {
        var state = State(name);
        foreach (var text in new[] { "đặt xe", "đặt xe trong 2 ngày", "tôi muốn đặt chiếc này", $"tôi đặt chiếc {name} vào hôm nay", $"Please book the {name} today" })
            Assert.Equal(42, AssistantBookingContinuation.Select(text, state)!.VehicleId);
    }

    [Theory]
    [InlineData("tôi không muốn đặt xe")]
    [InlineData("hủy đặt xe")]
    [InlineData("đặt xe cần giấy tờ gì?")]
    [InlineData("đặt xe rồi")]
    [InlineData("how do I book this car?")]
    [InlineData("tôi muốn đặt BMW 320i hôm nay")]
    [InlineData("tôi muốn thuê tài xế")]
    [InlineData("đặt Lexus NX với ngân sách 500k/ngày")]
    [InlineData("đặt Lexus NX và giao tận nơi")]
    [InlineData("database")]
    public void Other_vehicles_policy_negation_and_past_bookings_keep_semantic_routing(string text)
        => Assert.Null(AssistantBookingContinuation.Select(text, State()));

    [Fact]
    public void Selection_uses_named_vehicle_or_ordinal_and_clarifies_ambiguity()
    {
        var state = State(); state.ShownVehicles.Add(new(2, 99, 500000, "Toyota Vios"));
        Assert.Equal(99, AssistantBookingContinuation.Select("đặt Toyota Vios hôm nay", state)!.VehicleId);
        Assert.Equal(99, AssistantBookingContinuation.Select("đặt xe thứ hai", state)!.VehicleId);
        state.FocusVehicleId = null;
        Assert.Null(AssistantBookingContinuation.Select("đặt xe", state)!.VehicleId);
        state.LastIntent = "BOOKING_REQUEST";
        Assert.Equal(99, AssistantBookingContinuation.Select("Toyota Vios", state)!.VehicleId);
        state.ShownVehicles.Add(new(3, 100, 1200000, "Lexus NX"));
        Assert.Null(AssistantBookingContinuation.Select("đặt Lexus NX", state)!.VehicleId);
    }

    [Fact]
    public void Today_uses_accepted_turn_in_Vietnam_and_never_guesses_a_return_or_clock()
    {
        var previous = new AssistantRentalPeriod("2026-11-01", "2026-11-04");
        var result = AssistantBookingContinuation.Period("tôi đặt chiếc Lexus NX vào hôm nay", new(2026, 12, 3, 18, 30, 0, DateTimeKind.Utc), "vi", previous);
        Assert.Equal(new AssistantRentalPeriod("2026-12-04", null), result);
        Assert.Equal(new AssistantRentalPeriod("2026-12-05", null), AssistantBookingContinuation.Period("book this car tomorrow", new(2026, 12, 4, 3, 0, 0, DateTimeKind.Utc), "en", null));
    }

    [Fact]
    public void Return_followup_preserves_pickup_and_records_only_explicit_clocks()
    {
        var state = State(); state.LastIntent = "BOOKING_REQUEST";
        Assert.Equal(42, AssistantBookingContinuation.Select("trả ngày mai lúc 16h", state)!.VehicleId);
        var result = AssistantBookingContinuation.Period("trả ngày mai lúc 16h", new(2026, 12, 4, 3, 0, 0, DateTimeKind.Utc), "vi", new("2026-12-04", null));
        Assert.Equal(new AssistantRentalPeriod("2026-12-04", "2026-12-05T16:00:00+07:00"), result);
        Assert.Null(AssistantBookingContinuation.Select("xe này có bảo hiểm không", state));
    }

    [Fact]
    public void Clock_only_reply_fills_the_missing_endpoint_without_repeating_the_question()
    {
        var now = new DateTime(2026, 12, 4, 3, 0, 0, DateTimeKind.Utc);
        var previous = new AssistantRentalPeriod("2026-12-04", "2026-12-05T16:00:00+07:00");
        var result = AssistantBookingContinuation.Period("14h", now, "vi", previous);
        Assert.Equal(new AssistantRentalPeriod("2026-12-04T14:00:00+07:00", previous.EndAt), result);
        var detail = new AssistantToolResult("vehicles.detail", JsonSerializer.SerializeToElement(new { id = 42, brandName = "Lexus", modelName = "NX" }));
        var answer = AssistantBookingContinuation.Answer(detail, result, "vi");
        Assert.DoesNotContain("lúc mấy giờ", answer.Content);
        Assert.Contains("Đặt xe nhanh", answer.Content);
    }

    [Fact]
    public void Duration_keeps_the_requested_days_without_inventing_clocks()
    {
        var now = new DateTime(2026, 12, 4, 3, 0, 0, DateTimeKind.Utc);
        Assert.Equal(new AssistantRentalPeriod("2026-12-04", "2026-12-06"), AssistantBookingContinuation.Period("đặt xe hôm nay trong 2 ngày", now, "vi", null));
        Assert.Equal(new AssistantRentalPeriod("2026-12-04T14:00:00+07:00", "2026-12-06"), AssistantBookingContinuation.Period("trong 2 ngày", now, "vi", new("2026-12-04T14:00:00+07:00", null)));
    }

    [Theory]
    [InlineData("vi", "ngày nào?")]
    [InlineData("en", "pickup date")]
    public void Missing_booking_details_need_a_question_not_a_policy_source(string locale, string expected)
    {
        var detail = new AssistantToolResult("vehicles.detail", JsonSerializer.SerializeToElement(new { id = 42, brandName = "Lexus", modelName = "NX" }));
        var answer = AssistantBookingContinuation.Answer(detail, null, locale);
        Assert.Equal("clarification", answer.Outcome);
        Assert.Equal("BOOKING_DETAILS_REQUIRED", answer.ReasonCode);
        Assert.Contains(expected, answer.Content);
        Assert.Single(answer.Cards); Assert.Empty(answer.Sources);
        Assert.DoesNotContain("chưa xác minh", AssistantBusinessNarrativeGuard.Apply(answer).Content);
        Assert.False(AssistantEvidenceGuard.NeedsVerification(answer.Content));
    }

    [Theory]
    [InlineData("Lexus", "NX", "NX NX 350h Plug-in Hybrid", "Lexus NX 350h Plug-in Hybrid")]
    [InlineData("Toyota", "Vios", "Vios 1.5G", "Toyota Vios 1.5G")]
    [InlineData("Land Rover", "Range Rover", "Range Rover Sport", "Land Rover Range Rover Sport")]
    public void Vehicle_name_merges_only_overlapping_words(string brand, string model, string variant, string expected)
        => Assert.Equal(expected, AssistantVehicleOverview.Name(brand, model, variant));
}
