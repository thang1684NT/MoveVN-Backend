using FluentAssertions;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.Logging.Abstractions;
using MoveVN.Application.Modules.Assistant;
using MoveVN.Infrastructure.Services.Assistant;

namespace MoveVN.Tests;

public class RentalRequirementsFaqTests
{
    [Theory]
    [InlineData("Thuê xe cần giấy tờ gì?")]
    [InlineData("THUE XE CAN GIAY TO GI ???")]
    [InlineData("Thuê xe cần mang gì?")]
    [InlineData("Thuê xe có cần bằng lái không?")]
    public void Known_questions_use_platform_requirements(string question)
    {
        var answer = RentalRequirementsFaq.TryAnswer(question);
        answer.Should().NotBeNull();
        answer!.Content.Should().Contain("CCCD").And.Contain("giấy phép lái xe").And.Contain("hạng bằng");
        answer.Sources.Should().BeEmpty();
        answer.Cards.Should().BeEmpty();
    }

    [Theory]
    [InlineData("Thuê xe cần giấy tờ gì và tìm xe Đà Nẵng giúp tôi")]
    [InlineData("Tôi muốn xem booking của mình")]
    [InlineData("Thuê xe cần đặt cọc bao nhiêu?")]
    [InlineData("Tìm xe phù hợp với tôi")]
    public void Mixed_and_live_data_questions_still_use_ai(string question) =>
        RentalRequirementsFaq.TryAnswer(question).Should().BeNull();

    [Theory]
    [InlineData("pipeline")]
    [InlineData("agent")]
    public async Task Documents_question_completes_in_both_modes_even_when_ai_is_unavailable(string mode)
    {
        await using var f = await AssistantTestFixture.CreateAsync();
        f.Provider.Failure = new AssistantProviderException("AI_UNAVAILABLE");
        f.Provider.Hits = [];
        var service = f.Service();
        var conversation = await service.CreateAsync(1, default);
        var message = await service.SendAsync(conversation.Id, 1, new(Guid.NewGuid(), "Thuê xe cần giấy tờ gì?"), default);
        var configuration = new ConfigurationBuilder().AddInMemoryCollection(new Dictionary<string, string?> { ["Assistant:Mode"] = mode }).Build();
        var processor = new AssistantProcessor(f.Db, f.Session(), f.Provider, f.Provider, f.Provider,
            f.Notifications, NullLogger<AssistantProcessor>.Instance, configuration);
        await processor.ProcessMessageAsync(message.Id, default);
        await processor.ProcessMessageAsync(message.Id, default);
        var result = await service.GetMessageAsync(conversation.Id, message.Id, 1, default);
        result.Status.Should().Be("Completed");
        result.Answer!.Content.Should().Contain("CCCD").And.Contain("giấy phép lái xe");
        f.Provider.Completions.Should().Be(0);
        var history = await service.HistoryAsync(conversation.Id, 1, false, 1, 50, default);
        history.Items.Select(x => x.Role).Should().Equal("user", "assistant");
    }
}
