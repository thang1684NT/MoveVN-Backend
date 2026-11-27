using FluentAssertions;
using System.Text.Json;
using MoveVN.Application.Modules.Assistant;
using MoveVN.Infrastructure.Services.Assistant;

namespace MoveVN.Tests;

public sealed class AssistantNumericResilienceTests
{
    [Theory]
    [InlineData("Tìm xe dưới -500000 đồng mỗi ngày")]
    [InlineData("Tìm xe dưới - 500k mỗi ngày")]
    [InlineData("Find a car under −500000 VND per day")]
    [InlineData("Tìm xe dưới 9999999999999999999999999999 triệu mỗi ngày")]
    public void Invalid_money_cannot_become_a_positive_filter_or_overflow(string message)
    {
        var state = new ConversationState();
        var observe = () => AssistantConversationObligations.Observe(state, message, Guid.NewGuid(), 1, DateTime.UtcNow);
        observe.Should().NotThrow();
        state.ActiveFilters["dailyPriceTo"].Should().BeNull();
        var apply = () => AssistantStateReducer.Apply(state, new() { ["dailyPriceTo"] = 500000 }, message);
        apply.Should().NotThrow();
        state.ActiveFilters["dailyPriceTo"].Should().BeNull();
    }

    [Theory]
    [InlineData("Tìm xe dưới 500000 đồng mỗi ngày", 500000)]
    [InlineData("Tìm xe dưới 1,5 triệu mỗi ngày", 1500000)]
    [InlineData("Find a car for 500k - 1500k VND per day", 1500000)]
    public void Ordinary_prices_and_range_separators_keep_their_value(string message, int money)
    {
        var state = new ConversationState();
        AssistantStateReducer.Apply(state, new() { ["dailyPriceTo"] = money }, message);
        state.ActiveFilters["dailyPriceTo"]!.GetValue<int>().Should().Be(money);
    }

    [Fact]
    public void Huge_model_generated_prices_are_rejected_without_overflow()
    {
        AssistantToolResult[] facts = [new("vehicles.search", JsonSerializer.SerializeToElement(new {
            items = new[] { new { id = 1, pricePerDay = 500000 } } }))];
        AssistantPriceGuard.Unsupported("The rental price is 9999999999999999999999999999 million VND per day.", facts).Should().BeTrue();
    }
}
