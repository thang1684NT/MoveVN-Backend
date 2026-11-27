using FluentAssertions;
using MoveVN.Application.Common.Exceptions;
using MoveVN.Infrastructure.Services.Assistant;

namespace MoveVN.Tests;

public sealed class AssistantInputResilienceTests
{
    public static IEnumerable<object[]> InvalidMessages()
    {
        var cases = new[] { "", " ", "\r\n\t", "\u200b\u202e\u2066", "\0\a\b", new string('a', 2001), "\ud800", "\udfff", "hi\ud800there" };
        for (var i = 0; i < cases.Length; i++) yield return [i, cases[i]];
    }

    [Theory]
    [MemberData(nameof(InvalidMessages))]
    public async Task Invalid_input_is_rejected_and_the_same_conversation_can_answer_again(int caseId, string content)
    {
        await using var f = await AssistantTestFixture.CreateAsync();
        var conversation = await f.Service().CreateAsync(1, default);
        var send = () => f.Service().SendAsync(conversation.Id, 1, new(Guid.NewGuid(), content), default);
        await send.Should().ThrowAsync<ValidationException>($"invalid input case {caseId} must be rejected");
        f.Scheduler.Calls.Should().Be(0);
        var next = await f.Service().SendAsync(conversation.Id, 1, new(Guid.NewGuid(), "Xin chào"), default);
        next.Status.Should().Be("Completed");
        next.Answer!.Content.Should().NotBeNullOrWhiteSpace();
        next.TurnSequence.Should().Be(1);
    }

    [Theory]
    [InlineData("hi 👨‍👩‍👧‍👦 🚗")]
    [InlineData("Xin cha\u0300o")]
    [InlineData("hello\r\n\t")]
    [InlineData("\u202ehello\u2069")]
    [InlineData("he\u200bllo")]
    [InlineData("hello\0\a\b")]
    public async Task Valid_unicode_and_copy_paste_noise_keep_greetings_usable(string content)
    {
        await using var f = await AssistantTestFixture.CreateAsync();
        var conversation = await f.Service().CreateAsync(1, default);
        var response = await f.Service().SendAsync(conversation.Id, 1, new(Guid.NewGuid(), content), default);
        response.Status.Should().Be("Completed");
        response.Answer!.Outcome.Should().Be("small_talk");
    }

    [Theory]
    [InlineData("AI_TIMEOUT")]
    [InlineData("AI_RATE_LIMITED")]
    [InlineData("AI_INVALID_RESPONSE")]
    [InlineData("AI_PROVIDER_ERROR")]
    [InlineData("AI_UNAVAILABLE")]
    public async Task Failed_model_turn_does_not_poison_the_next_message(string code)
    {
        await using var f = await AssistantTestFixture.CreateAsync();
        var conversation = await f.Service().CreateAsync(1, default);
        f.Provider.Failure = new MoveVN.Application.Modules.Assistant.AssistantProviderException(code);
        var failed = await f.Service().SendAsync(conversation.Id, 1, new(Guid.NewGuid(), "Thuê xe cần những giấy tờ gì?"), default);
        await f.Processor().ProcessMessageAsync(failed.Id, default);
        var result = await f.Service().GetMessageAsync(conversation.Id, failed.Id, 1, default);
        result.Status.Should().BeOneOf("Failed", "Completed");
        if (result.Status == "Failed") result.ErrorCode.Should().Be(code);
        else
        {
            result.Answer!.Content.Should().NotBeNullOrWhiteSpace();
            result.Answer.Outcome.Should().BeOneOf("partial", "insufficient_evidence", "clarification");
        }
        f.Provider.Failure = null;
        var next = await f.Service().SendAsync(conversation.Id, 1, new(Guid.NewGuid(), "Xin chào"), default);
        next.Status.Should().Be("Completed");
        next.Answer!.Content.Should().NotBeNullOrWhiteSpace();
    }
}
