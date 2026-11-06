using FluentAssertions;
using MoveVN.Domain.Entities;
using Microsoft.EntityFrameworkCore;
using MoveVN.Application.Common.Errors;
using MoveVN.Application.Common.Exceptions;
using MoveVN.Application.Modules.Assistant;

namespace MoveVN.Tests;

public class AssistantServiceTests
{
    [Fact]
    public async Task Historical_answer_is_hidden_after_source_is_deactivated()
    {
        await using var f = await AssistantTestFixture.CreateAsync();
        var conversation = await f.Service().CreateAsync(1, default);
        var message = await f.Service().SendAsync(conversation.Id, 1, new(Guid.NewGuid(), "policy?"), default);
        await f.Processor().ProcessMessageAsync(message.Id, default);
        (await f.Db.CmsPages.SingleAsync()).IsActive = false;
        await f.Db.SaveChangesAsync();
        var result = await f.Service().GetMessageAsync(conversation.Id, message.Id, 1, default);
        result.Status.Should().Be("Stale");
        result.Answer.Should().BeNull();
        var history = await f.Service().HistoryAsync(conversation.Id, 1, false, 1, 50, default);
        history.Items.Last().Status.Should().Be("Stale");
        history.Items.Last().Answer.Should().BeNull();
    }
    [Fact]
    public async Task Completion_has_verified_sources_and_replaying_job_does_not_duplicate_answer()
    {
        await using var f = await AssistantTestFixture.CreateAsync();
        var service = f.Service();
        var conversation = await service.CreateAsync(1, default);
        var message = await service.SendAsync(conversation.Id, 1, new(Guid.NewGuid(), "Rental requirements?"), default);
        message.Status.Should().Be("Queued");
        await f.Processor().ProcessMessageAsync(message.Id, default);
        await f.Processor().ProcessMessageAsync(message.Id, default);
        var result = await service.GetMessageAsync(conversation.Id, message.Id, 1, default);
        result.Status.Should().Be("Completed");
        result.Answer!.Content.Should().Be("Bring a valid driving license.");
        result.Answer.Sources.Should().ContainSingle().Which.Slug.Should().Be("rental-policy");
        f.Provider.Completions.Should().Be(1);
        await service.FeedbackAsync(conversation.Id, 1, new(message.Id, true), default);
        ((await f.Documents.ReadAsync<AssistantMessage>(x => true, default)).Single()).Helpful.Should().BeTrue();
        var history = await service.HistoryAsync(conversation.Id, 1, false, 1, 50, default);
        history.Items.Select(x => x.Role).Should().Equal("user", "assistant");
    }

    [Fact]
    public async Task Same_client_id_returns_same_message_but_different_content_conflicts()
    {
        await using var f = await AssistantTestFixture.CreateAsync();
        var service = f.Service();
        var conversation = await service.CreateAsync(1, default);
        var request = new SendAssistantMessageRequest(Guid.NewGuid(), "hello");
        var first = await service.SendAsync(conversation.Id, 1, request, default);
        var second = await service.SendAsync(conversation.Id, 1, request, default);
        second.Id.Should().Be(first.Id);
        (await f.Documents.ReadAsync<AssistantMessage>(x => true, default)).Count.Should().Be(1);
        var act = () => service.SendAsync(conversation.Id, 1, request with { Content = "different" }, default);
        (await act.Should().ThrowAsync<AppException>()).Which.ErrorCode.Should().Be(ErrorCode.ASSISTANT_CONFLICT);
    }

    [Fact]
    public async Task All_customer_operations_reject_other_users_conversation()
    {
        await using var f = await AssistantTestFixture.CreateAsync();
        var service = f.Service();
        var conversation = await service.CreateAsync(1, default);
        var message = await service.SendAsync(conversation.Id, 1, new(Guid.NewGuid(), "hello"), default);
        var operations = new Func<Task>[] {
            () => service.SendAsync(conversation.Id, 2, new(Guid.NewGuid(), "hello"), default),
            () => service.HistoryAsync(conversation.Id, 2, false, 1, 50, default),
            () => service.GetMessageAsync(conversation.Id, message.Id, 2, default),
            () => service.FeedbackAsync(conversation.Id, 2, new(message.Id, true), default),
            () => service.HandoffAsync(conversation.Id, 2, new(true, "Help", "Help me"), default)
        };
        foreach (var act in operations)
            (await act.Should().ThrowAsync<AppException>()).Which.ErrorCode.Should().Be(ErrorCode.FORBIDDEN);
    }

    [Theory]
    [InlineData(0, false)]
    [InlineData(1, true)]
    [InlineData(2000, true)]
    [InlineData(2001, false)]
    public void Message_validation_matches_documented_limits(int length, bool valid) =>
        new SendAssistantMessageValidator().Validate(new SendAssistantMessageRequest(Guid.NewGuid(), new string('x', length))).IsValid.Should().Be(valid);

    [Theory]
    [InlineData(null)]
    [InlineData("")]
    [InlineData("   ")]
    public void Missing_message_is_invalid(string? content) =>
        new SendAssistantMessageValidator().Validate(new SendAssistantMessageRequest(Guid.NewGuid(), content!)).IsValid.Should().BeFalse();

    [Fact]
    public async Task Handoff_requires_confirmation_and_customer_role()
    {
        await using var f = await AssistantTestFixture.CreateAsync();
        var service = f.Service();
        var customer = await service.CreateAsync(1, default);
        var noConsent = () => service.HandoffAsync(customer.Id, 1, new(false, "Help", "Help me"), default);
        await noConsent.Should().ThrowAsync<ValidationException>();
        var staff = await service.CreateAsync(3, default);
        var noRole = () => service.HandoffAsync(staff.Id, 3, new(true, "Help", "Help me"), default);
        (await noRole.Should().ThrowAsync<AppException>()).Which.ErrorCode.Should().Be(ErrorCode.FORBIDDEN);
        (await f.Db.SupportTickets.CountAsync()).Should().Be(0);
    }

    [Fact]
    public async Task Handoff_is_idempotent_and_routes_new_messages_to_ticket()
    {
        await using var f = await AssistantTestFixture.CreateAsync();
        var service = f.Service();
        var conversation = await service.CreateAsync(1, default);
        var pending = await service.SendAsync(conversation.Id, 1, new(Guid.NewGuid(), "help"), default);
        var request = new AssistantHandoffRequest(true, "Need staff", "Please help");
        var first = await service.HandoffAsync(conversation.Id, 1, request, default);
        var second = await service.HandoffAsync(conversation.Id, 1, request, default);
        second.TicketId.Should().Be(first.TicketId);
        first.Status.Should().Be("WaitingForStaff");
        (await f.Db.SupportTickets.CountAsync()).Should().Be(1);
        (await service.GetMessageAsync(conversation.Id, pending.Id, 1, default)).Status.Should().Be("Cancelled");
        var message = await service.SendAsync(conversation.Id, 1, new(Guid.NewGuid(), "Follow up"), default);
        message.Status.Should().Be("Delivered");
        message.TicketMessageId.Should().NotBeNull();
        (await f.Db.TicketMessages.CountAsync()).Should().Be(2);
        f.Notifications.Sent.Should().BeEmpty();
        (await f.Db.AssistantNotifications.CountAsync()).Should().Be(4);
    }

    [Theory]
    [InlineData("AI_UNAVAILABLE")]
    [InlineData("AI_PROVIDER_ERROR")]
    [InlineData("AI_INVALID_RESPONSE")]
    public async Task Provider_failures_are_explicit_not_fake_answers(string code)
    {
        await using var f = await AssistantTestFixture.CreateAsync();
        f.Provider.Failure = new AssistantProviderException(code);
        var conversation = await f.Service().CreateAsync(1, default);
        var message = await f.Service().SendAsync(conversation.Id, 1, new(Guid.NewGuid(), "Find a rental car"), default);
        await f.Processor().ProcessMessageAsync(message.Id, default);
        var result = await f.Service().GetMessageAsync(conversation.Id, message.Id, 1, default);
        result.Status.Should().Be("Failed");
        result.ErrorCode.Should().Be(code);
        result.Answer.Should().BeNull();
    }

    [Fact]
    public async Task Timeout_is_recorded_and_expired_worker_lease_is_recovered()
    {
        await using var f = await AssistantTestFixture.CreateAsync();
        f.Provider.Failure = new OperationCanceledException();
        var conversation = await f.Service().CreateAsync(1, default);
        var message = await f.Service().SendAsync(conversation.Id, 1, new(Guid.NewGuid(), "Find a rental car"), default);
        var session = f.Session();
        var row = await session.SingleAsync<AssistantMessage>(x => true, default);
        row.Status = "Processing"; row.AttemptId = Guid.NewGuid(); row.LeaseUntil = DateTime.UtcNow.AddMinutes(-1);
        await session.SaveChangesAsync();
        await f.Processor().ProcessPendingAsync(default);
        var result = await f.Service().GetMessageAsync(conversation.Id, message.Id, 1, default);
        result.ErrorCode.Should().Be("AI_TIMEOUT");
        result.Status.Should().Be("Failed");
    }

    [Theory]
    [InlineData("stale")]
    [InlineData("inactive")]
    [InlineData("invented")]
    [InlineData("unknown")]
    public async Task Retrieval_rejects_untrusted_or_outdated_sources(string scenario)
    {
        await using var f = await AssistantTestFixture.CreateAsync();
        if (scenario == "stale") f.Provider.Hits = [new(1, 9, "Bring a valid driving license.")];
        if (scenario == "invented") f.Provider.Hits = [new(1, 1, "Invented refund guarantee")];
        if (scenario == "unknown") f.Provider.Hits = [new(99, 1, "Bring a valid driving license.")];
        if (scenario == "inactive") { (await f.Db.CmsPages.SingleAsync()).IsActive = false; await f.Db.SaveChangesAsync(); }
        var conversation = await f.Service().CreateAsync(1, default);
        var message = await f.Service().SendAsync(conversation.Id, 1, new(Guid.NewGuid(), "policy?"), default);
        await f.Processor().ProcessMessageAsync(message.Id, default);
        var result = await f.Service().GetMessageAsync(conversation.Id, message.Id, 1, default);
        result.ErrorCode.Should().Be("AI_INVALID_SOURCE");
        result.Answer.Should().BeNull();
        f.Provider.Completions.Should().Be(0);
    }

    [Fact]
    public async Task Source_changed_during_generation_is_rejected()
    {
        await using var f = await AssistantTestFixture.CreateAsync();
        f.Provider.BeforeComplete = async () => { (await f.Db.CmsPages.SingleAsync()).Version++; await f.Db.SaveChangesAsync(); };
        var conversation = await f.Service().CreateAsync(1, default);
        var message = await f.Service().SendAsync(conversation.Id, 1, new(Guid.NewGuid(), "policy?"), default);
        await f.Processor().ProcessMessageAsync(message.Id, default);
        (await f.Service().GetMessageAsync(conversation.Id, message.Id, 1, default)).ErrorCode.Should().Be("AI_INVALID_SOURCE");
    }

    [Fact]
    public async Task Outbox_failure_does_not_rollback_handoff_and_is_retried_with_stable_deduplication_key()
    {
        await using var f = await AssistantTestFixture.CreateAsync();
        var conversation = await f.Service().CreateAsync(1, default);
        await f.Service().HandoffAsync(conversation.Id, 1, new(true, "Help", "Need staff"), default);
        f.Notifications.Fail = true;
        await f.Processor().ProcessPendingAsync(default);
        ((await f.Documents.ReadAsync<AssistantConversation>(x => true, default)).Single()).TicketId.Should().NotBeNull();
        (await f.Db.AssistantNotifications.CountAsync(x => x.SentAt != null)).Should().Be(0);
        foreach (var row in await f.Db.AssistantNotifications.ToListAsync()) row.AvailableAt = DateTime.UtcNow.AddMinutes(-1);
        await f.Db.SaveChangesAsync();
        f.Notifications.Fail = false;
        await f.Processor().ProcessPendingAsync(default);
        f.Notifications.Sent.Should().HaveCount(2).And.OnlyContain(x => x.DeduplicationKey!.StartsWith("assistant:"));
        (await f.Db.AssistantNotifications.CountAsync(x => x.SentAt != null)).Should().Be(2);
    }
}
