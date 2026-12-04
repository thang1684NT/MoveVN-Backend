using System.Text.Json;
using MoveVN.Application.Modules.Assistant;
using MoveVN.Infrastructure.Services.Assistant;

namespace MoveVN.Tests;

public class AssistantBookingProgressTests
{
    private static readonly DateTime Accepted = new(2026, 12, 4, 3, 0, 0, DateTimeKind.Utc);
    private static ConversationState State(string name = "VinFast VF 5") => new() {
        FocusVehicleId = 42, LastIntent = "BOOKING_REQUEST", ShownVehicles = [new(1, 42, 735000, name)]
    };
    private static AssistantToolResult Detail(string name) => new("vehicles.detail", JsonSerializer.SerializeToElement(new {
        id = 42, brandName = name, modelName = "", pricePerDay = 735000,
        description = "Long owner description already shown", features = new[] { "ABS", "ADAS" }
    }));

    [Theory]
    [InlineData("VinFast VF 5")]
    [InlineData("Lexus NX")]
    [InlineData("Toyota Vios")]
    [InlineData("Honda Air Blade")]
    public void Exact_customer_transcript_keeps_dates_and_fills_each_pending_clock(string name)
    {
        var state = State(name);
        var progress = AssistantBookingContinuation.Update(state, 42, "đặt xe này", Accepted, "vi", null);
        foreach (var text in new[] { "nhận xe hôm này và trả vào 2 ngày tới", "12h đi", "12h lun", "12h" })
        {
            // The next worker receives only persisted state, not an in-memory object.
            state = JsonSerializer.Deserialize<ConversationState>(JsonSerializer.Serialize(state, AgentJson.Options), AgentJson.Options)!;
            Assert.Equal(42, AssistantBookingContinuation.Select(text, state)!.VehicleId);
            progress = AssistantBookingContinuation.Update(state, 42, text, Accepted, "vi", null);
            var answer = AssistantBookingContinuation.Answer(Detail(name), AssistantBookingContinuation.ProgressPeriod(progress), "vi", progress, continued: true);
            Assert.Equal("2026-12-04", progress.PickupDate);
            Assert.Equal("2026-12-06", progress.ReturnDate);
            if (text.Contains("nhận xe"))
            {
                Assert.Equal("pickupTime", AssistantBookingContinuation.PendingField(progress));
                Assert.Contains("Bạn muốn nhận xe lúc mấy giờ?", answer.Content);
                Assert.Empty(answer.Cards);
            }
            else if (text == "12h đi")
            {
                Assert.Equal("12:00", progress.PickupTime); Assert.Null(progress.ReturnTime);
                Assert.Contains("Bạn muốn trả xe lúc mấy giờ?", answer.Content);
                Assert.DoesNotContain("Bạn muốn nhận xe lúc mấy giờ?", answer.Content);
                Assert.Empty(answer.Cards);
            }
            else
            {
                Assert.Equal("12:00", progress.PickupTime); Assert.Equal("12:00", progress.ReturnTime);
                Assert.Equal("BOOKING_READY", answer.ReasonCode);
                Assert.Equal("answered", answer.Outcome);
                Assert.Contains("04/12/2026 12:00", answer.Content); Assert.Contains("06/12/2026 12:00", answer.Content);
                Assert.DoesNotContain("lúc mấy giờ", answer.Content);
                Assert.Equal(new AssistantRentalPeriod("2026-12-04T12:00:00+07:00", "2026-12-06T12:00:00+07:00"), answer.RentalPeriod);
                Assert.False(answer.Cards.Single().Data.TryGetProperty("description", out _));
                Assert.False(answer.Cards.Single().Data.TryGetProperty("features", out _));
            }
        }
    }

    [Theory]
    [InlineData("nhận xe hôm nay và trả sau 2 ngày")]
    [InlineData("nhận xe hôm này và trả vào 2 ngày tới")]
    [InlineData("pickup today and return in 2 days")]
    public void Relative_return_is_resolved_to_a_calendar_day(string text)
    {
        var progress = AssistantBookingContinuation.Update(State(), 42, text, Accepted, "vi", null);
        Assert.Equal("2026-12-04", progress.PickupDate); Assert.Equal("2026-12-06", progress.ReturnDate);
    }

    [Fact]
    public void Invalid_or_ambiguous_clock_does_not_destroy_known_slots()
    {
        var state = State();
        AssistantBookingContinuation.Update(state, 42, "nhận hôm nay trả sau 2 ngày", Accepted, "vi", null);
        var progress = AssistantBookingContinuation.Update(state, 42, "25h đi", Accepted, "vi", null);
        Assert.Equal("invalidClock", progress.Issue); Assert.Null(progress.PickupTime);
        AssistantBookingContinuation.Update(state, 42, "12h đi", Accepted, "vi", null);
        AssistantBookingContinuation.Update(state, 42, "12h luôn", Accepted, "vi", null);
        progress = AssistantBookingContinuation.Update(state, 42, "14h", Accepted, "vi", null);
        Assert.Equal("clockTarget", progress.Issue);
        Assert.Equal("12:00", progress.PickupTime); Assert.Equal("12:00", progress.ReturnTime);
        Assert.Equal(42, AssistantBookingContinuation.Select("trả", state)!.VehicleId);
        progress = AssistantBookingContinuation.Update(state, 42, "trả", Accepted, "vi", null);
        Assert.Null(progress.Issue); Assert.Equal("12:00", progress.PickupTime); Assert.Equal("14:00", progress.ReturnTime);
    }

    [Fact]
    public void Missing_days_do_not_discard_an_explicit_clock_and_a_new_vehicle_resets_slots()
    {
        var state = State();
        var progress = AssistantBookingContinuation.Update(state, 42, "12h đi", Accepted, "vi", null);
        Assert.Equal("12:00", progress.PickupTime); Assert.Null(progress.PickupDate);
        progress = AssistantBookingContinuation.Update(state, 42, "nhận hôm nay trả sau 2 ngày", Accepted, "vi", null);
        Assert.Equal("12:00", progress.PickupTime); Assert.Equal("returnTime", AssistantBookingContinuation.PendingField(progress));
        progress = AssistantBookingContinuation.Update(state, 99, "đặt xe khác", Accepted, "vi", new("2026-12-04", "2026-12-06"));
        Assert.Null(progress.PickupDate); Assert.Null(progress.PickupTime); Assert.Equal(99, progress.VehicleId);
    }

    [Fact]
    public void Legacy_utc_timestamps_keep_their_Vietnam_calendar_day_and_clock()
    {
        var state = State();
        var progress = AssistantBookingContinuation.Update(state, 42, "đặt xe", Accepted, "vi",
            new("2026-12-04T05:00:00Z", "2026-12-06T05:00:00Z"));
        Assert.Equal("2026-12-04", progress.PickupDate); Assert.Equal("12:00", progress.PickupTime);
        Assert.Equal("2026-12-06", progress.ReturnDate); Assert.Equal("12:00", progress.ReturnTime);
    }

    [Fact]
    public void Unlabelled_day_reply_fills_return_date_without_replacing_pickup()
    {
        var state = State();
        AssistantBookingContinuation.Update(state, 42, "nhận ngày mai", Accepted, "vi", null);
        var progress = AssistantBookingContinuation.Update(state, 42, "ngày kia", Accepted, "vi", null);
        Assert.Equal("2026-12-05", progress.PickupDate); Assert.Equal("2026-12-06", progress.ReturnDate);
        Assert.Equal("pickupTime", AssistantBookingContinuation.PendingField(progress));
        progress = AssistantBookingContinuation.Update(state, 42, "12h đi", Accepted, "vi", null);
        Assert.Equal("returnTime", AssistantBookingContinuation.PendingField(progress));
        progress = AssistantBookingContinuation.Update(state, 42, "12h lun", Accepted, "vi", null);
        Assert.Equal("ready", AssistantBookingContinuation.PendingField(progress));
    }

    [Fact]
    public void Past_pickup_and_invalid_return_prompt_only_the_endpoint_needing_correction()
    {
        var state = State();
        AssistantBookingContinuation.Update(state, 42, "nhận hôm nay trả sau 2 ngày", Accepted, "vi", null);
        var progress = AssistantBookingContinuation.Update(state, 42, "8h đi", Accepted, "vi", null);
        Assert.Equal("pastPickup", progress.Issue);
        Assert.Equal("pickupTime", AssistantBookingContinuation.PendingField(progress));
        progress = AssistantBookingContinuation.Update(state, 42, "12h đi", Accepted, "vi", null);
        Assert.Null(progress.Issue); Assert.Equal("returnTime", AssistantBookingContinuation.PendingField(progress));
        progress = AssistantBookingContinuation.Update(state, 42, "trả hôm nay lúc 11h", Accepted, "vi", null);
        Assert.Equal("returnBeforePickup", progress.Issue); Assert.Equal("returnTime", AssistantBookingContinuation.PendingField(progress));
    }
}
