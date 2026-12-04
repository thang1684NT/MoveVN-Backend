using System.Text.Json;
using MoveVN.Application.Modules.Assistant;
using MoveVN.Infrastructure.Services.Assistant;

namespace MoveVN.Tests;

public class AssistantVehicleSelectionTests
{
    private static ConversationState Selected() => new() {
        SelectedVehicle = new(42, "Lexus NX"), FocusVehicleId = 42,
        ShownVehicles = [new(1, 42, 100, "Lexus NX"), new(2, 77, 200, "Audi Q5")],
        BookingProgress = new() { VehicleId = 42, PickupDate = "2090-01-01", ReturnDate = "2090-01-03" }
    };

    [Theory]
    [InlineData("xe này ở đâu vậy")]
    [InlineData("cần giấy tờ gì")]
    [InlineData("thế còn cái đó thì sao")]
    [InlineData("12h lun")]
    public void Selection_outlives_page_changes_and_arbitrary_followups(string text)
    {
        var state = JsonSerializer.Deserialize<ConversationState>(JsonSerializer.Serialize(Selected(), AgentJson.Options), AgentJson.Options)!;
        Assert.Equal(42, AssistantVehicleSelection.Resolve(state, text, new(77)));
    }

    [Fact]
    public void Explicit_card_selection_can_replace_a_choice_and_resets_its_partial_booking()
    {
        var state = Selected();
        Assert.Equal(77, AssistantVehicleSelection.Resolve(state, "Cho tôi biết thêm về xe này", new(77, "assistant_card", Guid.NewGuid())));
        AssistantVehicleSelection.Set(state, new(77, "Audi Q5"));
        Assert.Equal(77, state.FocusVehicleId); Assert.Null(state.BookingProgress);
    }

    [Fact]
    public void Explicit_known_name_switches_but_comparing_alternatives_keeps_selection()
    {
        var state = Selected();
        Assert.Equal(77, AssistantVehicleSelection.Resolve(state, "tôi chọn Audi Q5", null));
        Assert.Equal(42, AssistantVehicleSelection.Resolve(state, "so sánh với Audi Q5", null));
    }

    [Fact]
    public void Merely_consulting_another_vehicle_does_not_replace_the_selection()
    {
        var state = Selected(); state.FocusVehicleId = 77;
        AssistantVehicleSelection.ObserveDetail(state, JsonSerializer.SerializeToElement(new { id = 77, brandName = "Audi", modelName = "Q5" }), "so sánh hai xe");
        Assert.Equal(42, state.FocusVehicleId); Assert.Equal(42, state.SelectedVehicle!.Id);
        Assert.NotNull(state.BookingProgress);
    }

    [Fact]
    public void A_new_search_does_not_invalidate_the_selected_vehicle_or_booking_progress()
    {
        var state = Selected(); state.LastIntent = "POLICY_QUERY";
        state.ShownVehicles = [new(1, 77, 200, "Audi Q5")];
        Assert.Equal(42, AssistantBookingContinuation.Select("đặt xe này", state)!.VehicleId);
        Assert.Equal(42, AssistantBookingContinuation.Select("12h lun", state)!.VehicleId);
    }

    [Fact]
    public void Cleared_selection_is_not_implicitly_replaced_by_the_current_page()
    {
        var state = new ConversationState { VehicleSelectionCleared = true };
        Assert.Null(AssistantVehicleSelection.Resolve(state, "xe nào phù hợp", new(77)));
        Assert.Equal(77, AssistantVehicleSelection.Resolve(state, "xe này", new(77, "assistant_card", Guid.NewGuid())));
    }
}
