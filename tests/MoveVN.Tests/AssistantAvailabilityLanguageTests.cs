using MoveVN.Application.Modules.Assistant;
using MoveVN.Infrastructure.Services.Assistant;

namespace MoveVN.Tests;

public class AssistantAvailabilityLanguageTests
{
    [Theory]
    [InlineData("Để kiểm tra xe còn trống, bạn cho mình biết ngày trả nhé.")]
    [InlineData("Mình sẽ kiểm tra xem xe còn trống không sau khi có ngày thuê.")]
    [InlineData("I can check whether the car is available once you choose dates.")]
    public void Asking_for_a_check_preserves_the_original_specific_question(string text)
    {
        AssistantAnswer answer = new(text, [], [], []);
        Assert.Equal(text, AssistantBusinessNarrativeGuard.Apply(answer).Content);
    }

    [Theory]
    [InlineData("Xe còn trống, bạn đặt luôn nhé.")]
    [InlineData("The car is available for your dates.")]
    [InlineData("Mình sẽ kiểm tra xe còn trống; chiếc khác có sẵn nhé.")]
    [InlineData("I can check if the car is available, and Toyota Vios is available now.")]
    [InlineData("Mình xác nhận xe còn trống.")]
    public void An_independent_availability_claim_still_requires_live_facts(string text)
    {
        AssistantAnswer answer = new(text, [], [], []);
        Assert.Equal("AVAILABILITY_UNVERIFIED", AssistantBusinessNarrativeGuard.Apply(answer).ReasonCode);
    }
}
