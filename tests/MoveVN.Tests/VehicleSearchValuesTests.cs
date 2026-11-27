using System.Text.Json.Nodes;
using MoveVN.Application.Common.Exceptions;
using MoveVN.Application.Common.Helpers;
using MoveVN.Application.Modules.Assistant;
using MoveVN.Application.Modules.Vehicles.DTOs;
using MoveVN.Infrastructure.Services.Assistant;

namespace MoveVN.Tests;

public class VehicleSearchValuesTests
{
    [Theory]
    [InlineData("type", " XE Ô TÔ ", "Car")]
    [InlineData("type", "motorcycle", "Motorbike")]
    [InlineData("fuel", "XĂNG", "Gasoline")]
    [InlineData("fuel", "EV", "Electric")]
    [InlineData("fuel", "PLUG_IN_HYBRID", "Plug-in Hybrid")]
    [InlineData("fuel", "hybrid sạc điện", "Plug-in Hybrid")]
    [InlineData("transmission", "số tự động", "Automatic")]
    [InlineData("transmission", " MT ", "Manual")]
    [InlineData("transmission", "cvt", "CVT")]
    [InlineData("transmission", "DCT", "DCT")]
    [InlineData("body", " mpv / minivan ", "MPV/Minivan")]
    [InlineData("body", "bán tải", "Pickup")]
    [InlineData("body", "suv", "SUV")]
    [InlineData("bike", "tay ga", "Scooter")]
    public void Catalog_values_have_one_canonical_representation(string field, string input, string expected)
        => Assert.Equal(expected, VehicleSearchValues.Category(input, field));

    [Fact]
    public void Automatic_group_preserves_specific_gearboxes_and_fuel_sets()
    {
        Assert.Equal("Automatic,CVT,DCT", VehicleSearchValues.Category("at", "transmission", true));
        Assert.Equal("CVT", VehicleSearchValues.Category("cvt", "transmission", true));
        Assert.Equal("Gasoline,Electric", VehicleSearchValues.Category("petrol, EV,gasoline", "fuel"));
        Assert.Equal("Plug-in Hybrid", VehicleSearchValues.Category("PHEV", "fuel"));
    }

    [Theory]
    [InlineData("5 chỗ", "5")]
    [InlineData("5-seater", "5")]
    [InlineData(" >= 7 seats ", ">=7")]
    [InlineData("ít nhất 5 chỗ", ">=5")]
    public void Seat_operators_keep_their_meaning(string raw, string expected)
        => Assert.Equal(expected, VehicleSearchValues.Seats(raw));

    [Theory]
    [InlineData("fuel", "solar")]
    [InlineData("transmission", "unknown-gearbox")]
    [InlineData("body", "comfortable")]
    public void Unknown_structured_values_are_validation_errors_not_empty_searches(string field, string value)
        => Assert.Throws<ValidationException>(() => VehicleSearchValues.Category(value, field));

    [Theory]
    [InlineData("0")]
    [InlineData("100")]
    [InlineData("five-ish")]
    public void Invalid_seat_requirements_are_not_silently_ignored(string value)
        => Assert.Throws<ValidationException>(() => VehicleSearchValues.Seats(value));

    [Fact]
    public void Invalid_price_dates_ids_and_coordinates_are_rejected_before_querying()
    {
        Assert.Throws<ValidationException>(() => VehicleSearchValues.Normalize(new() { PriceFrom = 800000, PriceTo = 500000 }));
        Assert.Throws<ValidationException>(() => VehicleSearchValues.Normalize(new() { PriceTo = -1 }));
        Assert.Throws<ValidationException>(() => VehicleSearchValues.Normalize(new() { StartDate = new(2026, 12, 5), EndDate = new(2026, 12, 4) }));
        Assert.Throws<ValidationException>(() => VehicleSearchValues.Normalize(new() { CustomerLat = 91 }));
        Assert.Throws<ValidationException>(() => VehicleSearchValues.Ids("1,not-an-id"));
        Assert.Equal("1,2", VehicleSearchValues.Ids("1, 2,1"));
    }

    [Fact]
    public void A_single_day_remains_browsing_and_is_normalized_as_Vietnam_time()
    {
        var filters = VehicleSearchValues.Normalize(new() { StartDate = new DateTime(2026, 12, 3, 8, 0, 0) });
        Assert.Equal(new DateTime(2026, 12, 3, 1, 0, 0, DateTimeKind.Utc), filters.StartDate);
        Assert.Null(filters.EndDate);
    }

    [Theory]
    [InlineData("Thành phố Hồ Chí Minh", "HCM", true)]
    [InlineData("Thành phố Đà Nẵng", "danang", true)]
    [InlineData("Phường Hải Châu", "HaiChau", true)]
    [InlineData("Quận 1", "Q.1", true)]
    [InlineData("Quận 10", "Q1", false)]
    public void Location_aliases_do_not_confuse_numbered_districts(string stored, string requested, bool expected)
        => Assert.Equal(expected, LocationText.Matches(stored, LocationText.Normalize(requested)));

    [Fact]
    public void Changing_fuel_preserves_seats_budget_dates_and_evidence()
    {
        var state = new ConversationState { ActiveFilters = new() { ["type"] = "car", ["seatsMin"] = 5,
            ["fuelType"] = "electric", ["dailyPriceTo"] = 900000, ["startAt"] = "2026-12-03T08:00:00+07:00" } };
        var original = new SlotEvidence("user_provided", "Confirmed", Guid.NewGuid(), 1, "3/12", DateTime.UtcNow);
        state.SlotEvidence["startAt"] = original;
        AssistantStateReducer.Apply(state, new() { ["fuelType"] = "petrol" }, "đổi sang xe xăng đi");
        Assert.Equal("Gasoline", state.ActiveFilters["fuelType"]!.GetValue<string>());
        Assert.Equal(5, state.ActiveFilters["seatsMin"]!.GetValue<int>());
        Assert.Equal(900000, state.ActiveFilters["dailyPriceTo"]!.GetValue<int>());
        Assert.Same(original, state.SlotEvidence["startAt"]);
    }

    [Theory]
    [InlineData("fuelType", "PHEV", "tôi muốn xe hybrid sạc điện", "Plug-in Hybrid")]
    [InlineData("transmission", "cvt", "xe hộp số CVT", "CVT")]
    [InlineData("transmission", "mt", "xe số sàn", "Manual")]
    [InlineData("transmission", "auto", "xe auto", "Automatic")]
    [InlineData("fuelType", "gas", "gas car", "Gasoline")]
    [InlineData("fuelType", "plug_in_hybrid", "plug-in hybrid car", "Plug-in Hybrid")]
    public void Aliases_are_normalized_before_evidence_validation(string field, string value, string text, string expected)
    {
        var state = AssistantStateReducer.Apply(new(), new() { [field] = value }, text);
        Assert.Equal(expected, state.ActiveFilters[field]!.GetValue<string>());
    }

    [Fact]
    public void Unknown_proposal_requests_clarification_and_a_valid_followup_unblocks_search()
    {
        var state = AssistantStateReducer.Apply(new(), new() { ["transmission"] = "space-drive" }, "xe hộp số space-drive");
        Assert.True(AssistantConversationObligations.SearchNeedsClarification(state));
        Assert.Null(state.ActiveFilters["transmission"]);
        AssistantStateReducer.Apply(state, new() { ["transmission"] = "manual" }, "số sàn đi");
        Assert.False(AssistantConversationObligations.SearchNeedsClarification(state));
        Assert.Equal("Manual", state.ActiveFilters["transmission"]!.GetValue<string>());
    }

    [Fact]
    public void A_followup_can_change_exact_seats_to_minimum_seats_without_losing_other_constraints()
    {
        var state = AssistantStateReducer.Apply(new(), new() { ["seatsMin"] = 5, ["fuelType"] = "electric" }, "xe 5 chỗ chạy điện");
        Assert.Equal("ExactSeats", state.SlotEvidence["seatsMin"].Precision);
        AssistantStateReducer.Apply(state, new() { ["seatsMin"] = 5 }, "ít nhất 5 chỗ cũng được");
        Assert.Equal("MinimumSeats", state.SlotEvidence["seatsMin"].Precision);
        Assert.Equal("Confirmed", state.SlotEvidence["seatsMin"].Confirmation);
        Assert.Equal("Electric", state.ActiveFilters["fuelType"]!.GetValue<string>());
    }

    [Fact]
    public void An_unverified_semantic_replacement_cannot_silently_search_with_the_old_fuel()
    {
        var state = new ConversationState { ActiveFilters = new() { ["fuelType"] = "Gasoline", ["seatsMin"] = 5 } };
        AssistantStateReducer.Apply(state, new() { ["fuelType"] = "Electric" }, "đổi sang loại chạy bằng pin");
        Assert.True(AssistantConversationObligations.SearchNeedsClarification(state));
        Assert.Equal("Gasoline", state.ActiveFilters["fuelType"]!.GetValue<string>());
        Assert.Equal(5, state.ActiveFilters["seatsMin"]!.GetValue<int>());
        AssistantStateReducer.Apply(state, new() { ["fuelType"] = "Electric" }, "xe điện nhé");
        Assert.False(AssistantConversationObligations.SearchNeedsClarification(state));
        Assert.Equal("Electric", state.ActiveFilters["fuelType"]!.GetValue<string>());
    }

    [Fact]
    public void A_negated_old_fuel_is_not_silently_reused_and_an_explicit_replacement_unblocks_it()
    {
        var state = new ConversationState { ActiveFilters = new() { ["fuelType"] = "Electric", ["seatsMin"] = 5 } };
        var message = Guid.NewGuid();
        AssistantConversationObligations.Observe(state, "không xe điện nữa", message, 2, DateTime.UtcNow);
        Assert.True(AssistantConversationObligations.SearchNeedsClarification(state));
        AssistantStateReducer.Apply(state, new() { ["fuelType"] = "gasoline" }, "xe xăng đi", message, 3);
        Assert.False(AssistantConversationObligations.SearchNeedsClarification(state));
        Assert.Equal("Gasoline", state.ActiveFilters["fuelType"]!.GetValue<string>());
        Assert.Equal(5, state.ActiveFilters["seatsMin"]!.GetValue<int>());
    }
}
