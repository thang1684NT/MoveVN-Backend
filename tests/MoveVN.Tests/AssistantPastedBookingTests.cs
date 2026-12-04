using System.Text.Json;
using MoveVN.Application.Modules.Assistant;
using MoveVN.Infrastructure.Services.Assistant;

namespace MoveVN.Tests;

public class AssistantPastedBookingTests
{
    private static readonly DateTime Accepted = new(2026, 12, 4, 3, 0, 0, DateTimeKind.Utc);
    private static ConversationState State() => new() { FocusVehicleId = 42, LastIntent = "BOOKING_REQUEST", ShownVehicles = [new(1, 42, 2940000, "Audi Q5")] };

    [Fact]
    public void Supplied_transcript_is_preserved_as_a_regression_fixture()
    {
        var transcript = File.ReadAllText(Path.Combine(AppContext.BaseDirectory, "Fixtures", "assistant-audi-booking-reschedule.txt"));
        Assert.Contains("lấy xe vào 12h trưa và trả xe vào 2 ngày tới", transcript);
        Assert.Contains("đổi ngày thuê qua ngày mai được không", transcript);
        Assert.Contains("xe ở trên á chuyển từ hôm nay sang ngày mai mới đặt", transcript);
    }

    [Theory]
    [InlineData("lấy xe vào 12h trưa và trả xe vào 2 ngày tới")]
    [InlineData("nhận xe vào 12h trưa và trả xe vào 2 ngày tới")]
    [InlineData("trả xe vào 2 ngày tới và lấy xe vào 12h trưa")]
    public void Pickup_clock_is_not_assigned_to_the_return_clause(string text)
    {
        var state = State();
        AssistantBookingContinuation.Update(state, 42, "tôi muốn đặt hôm nay lun", Accepted, "vi", null);
        Assert.Equal(42, AssistantBookingContinuation.Select(text, state)!.VehicleId);
        var progress = AssistantBookingContinuation.Update(state, 42, text, Accepted, "vi", null);
        Assert.Equal("2026-12-04", progress.PickupDate); Assert.Equal("12:00", progress.PickupTime);
        Assert.Equal("2026-12-06", progress.ReturnDate); Assert.Null(progress.ReturnTime);
        Assert.Equal("returnTime", AssistantBookingContinuation.PendingField(progress));
        progress = AssistantBookingContinuation.Update(state, 42, "nhận xe vào lúc 12h", Accepted, "vi", null);
        Assert.Null(progress.ReturnTime);
        Assert.Equal("returnTime", AssistantBookingContinuation.PendingField(progress));
    }

    [Theory]
    [InlineData("đổi ngày thuê qua ngày mai được không")]
    [InlineData("xe ở trên á chuyển từ hôm nay sang ngày mai mới đặt")]
    public void Date_edit_after_a_policy_question_keeps_the_same_vehicle_and_clarifies_duration(string text)
    {
        var state = State();
        AssistantBookingContinuation.Update(state, 42, "nhận hôm nay 12h trả sau 2 ngày 12h", Accepted, "vi", null);
        Assert.Null(AssistantBookingContinuation.Select("nhận xe cần mang giấy tờ gì", state));
        state.LastIntent = "POLICY_QUERY";
        state = JsonSerializer.Deserialize<ConversationState>(JsonSerializer.Serialize(state, AgentJson.Options), AgentJson.Options)!;
        Assert.Equal(42, AssistantBookingContinuation.Select(text, state)!.VehicleId);
        var progress = AssistantBookingContinuation.Update(state, 42, text, Accepted, "vi", null);
        Assert.Equal(42, progress.VehicleId);
        Assert.Equal("2026-12-05", progress.PickupDate); Assert.Equal("12:00", progress.PickupTime);
        Assert.Equal("2026-12-06", progress.ReturnDate); Assert.Equal("12:00", progress.ReturnTime);
        Assert.Equal("2026-12-07", progress.ProposedReturnDate); Assert.Equal("returnDateChoice", progress.Issue);
        Assert.Equal(42, AssistantBookingContinuation.Select("giữ 2 ngày", state)!.VehicleId);
        progress = AssistantBookingContinuation.Update(state, 42, "giữ 2 ngày", Accepted, "vi", null);
        Assert.Equal("2026-12-07", progress.ReturnDate); Assert.Null(progress.Issue);
        Assert.Equal("ready", AssistantBookingContinuation.PendingField(progress));
    }

    [Fact]
    public void Keeping_the_original_return_day_does_not_silently_extend_the_trip()
    {
        var state = State();
        AssistantBookingContinuation.Update(state, 42, "nhận hôm nay 12h trả sau 2 ngày 12h", Accepted, "vi", null);
        AssistantBookingContinuation.Update(state, 42, "đổi ngày thuê qua ngày mai được không", Accepted, "vi", null);
        var progress = AssistantBookingContinuation.Update(state, 42, "giữ ngày trả cũ", Accepted, "vi", null);
        Assert.Equal("2026-12-05", progress.PickupDate); Assert.Equal("2026-12-06", progress.ReturnDate);
        Assert.Null(progress.Issue); Assert.Null(progress.ProposedReturnDate);
        Assert.Null(AssistantBookingContinuation.Select("đổi ngày thuê của đơn 123 qua ngày mai", state));
    }

    [Fact]
    public void Explicit_return_day_resolves_the_reschedule_choice()
    {
        var state = State();
        AssistantBookingContinuation.Update(state, 42, "nhận hôm nay 12h trả sau 2 ngày 12h", Accepted, "vi", null);
        AssistantBookingContinuation.Update(state, 42, "đổi ngày thuê qua ngày mai được không", Accepted, "vi", null);
        var progress = AssistantBookingContinuation.Update(state, 42, "2026-12-07", Accepted, "vi", null);
        Assert.Equal("2026-12-05", progress.PickupDate); Assert.Equal("2026-12-07", progress.ReturnDate);
        Assert.Null(progress.Issue); Assert.Null(progress.ProposedReturnDate);
    }
}
