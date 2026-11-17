using FluentAssertions;
using MoveVN.Domain.Entities;
using Microsoft.EntityFrameworkCore;
using MoveVN.Application.Common.Errors;
using MoveVN.Application.Common.Exceptions;
using MoveVN.Application.Modules.Assistant;
using MoveVN.Application.Modules.SupportTickets.DTOs;
using MoveVN.Infrastructure.Services.Assistant;

namespace MoveVN.Tests;

public class AssistantPostgresTests
{
    [AssistantPostgresFact]
    public async Task End_to_end_handoff_claim_reply_history_and_close_use_real_transactions()
    {
        await using var f = await AssistantTestFixture.CreateAsync(true);
        var service = f.Service();
        var conversation = await service.CreateAsync(1, default);
        var message = await service.SendAsync(conversation.Id, 1, new(Guid.NewGuid(), "policy?"), default);
        await f.Processor().ProcessMessageAsync(message.Id, default);
        var handoff = await service.HandoffAsync(conversation.Id, 1, new(true, "Need staff", "Please help"), default);
        var claimed = await service.ClaimAsync(handoff.TicketId!.Value, 3, default);
        claimed!.Status.Should().Be("StaffActive");
        await service.SendAsync(conversation.Id, 1, new(Guid.NewGuid(), "One more question"), default);
        await f.Tickets().AddMessageAsync(handoff.TicketId.Value, 3, true, new AddTicketMessageRequest { Message = "Staff response" });
        var history = await service.HistoryAsync(conversation.Id, 1, false, 1, 50, default);
        history.TotalCount.Should().Be(5);
        history.Items.Count(x => x.Role == "assistant").Should().Be(1);
        history.Items.Last().Content.Should().Be("Staff response");
        (await service.HistoryAsync(conversation.Id, 3, true, 1, 50, default)).TotalCount.Should().Be(5);
        await f.Tickets().UpdateStatusAsync(handoff.TicketId.Value, 3, new UpdateSupportTicketStatusRequest { Status = "Closed" });
        (await service.ListAsync(1, 1, 20, default)).Items.Single().Status.Should().Be("Closed");
        var send = () => service.SendAsync(conversation.Id, 1, new(Guid.NewGuid(), "late"), default);
        (await send.Should().ThrowAsync<AppException>()).Which.ErrorCode.Should().Be(ErrorCode.ASSISTANT_CONFLICT);
        var reopen = () => f.Tickets().UpdateStatusAsync(handoff.TicketId.Value, 3, new() { Status = "Open" });
        await reopen.Should().ThrowAsync<AppException>();
        await using var verify = f.NewDb();
        (await verify.SupportTickets.SingleAsync()).Status.Should().Be("Closed");
    }

    [AssistantPostgresFact]
    public async Task Concurrent_handoff_and_claim_have_one_ticket_and_one_winning_staff()
    {
        await using var f = await AssistantTestFixture.CreateAsync(true);
        var conversation = await f.Service().CreateAsync(1, default);
        async Task<AssistantConversationResponse> Handoff()
        {
            await using var db = f.NewDb();
            return await f.Service(db).HandoffAsync(conversation.Id, 1, new(true, "Help", "Help me"), default);
        }
        var handoffs = await Task.WhenAll(Handoff(), Handoff());
        handoffs.Select(x => x.TicketId).Distinct().Should().ContainSingle();
        (await f.Db.SupportTickets.CountAsync()).Should().Be(1);
        async Task<bool> Claim(long staffId)
        {
            await using var db = f.NewDb();
            try { await f.Service(db).ClaimAsync(handoffs[0].TicketId!.Value, staffId, default); return true; }
            catch (AppException ex) when (ex.ErrorCode == ErrorCode.ASSISTANT_CONFLICT) { return false; }
        }
        (await Task.WhenAll(Claim(3), Claim(4))).Count(x => x).Should().Be(1);
    }

    [AssistantPostgresFact]
    public async Task Concurrent_send_is_idempotent_and_different_ids_cannot_overlap_processing()
    {
        await using var f = await AssistantTestFixture.CreateAsync(true);
        var conversation = await f.Service().CreateAsync(1, default);
        var request = new SendAssistantMessageRequest(Guid.NewGuid(), "hello");
        async Task<AssistantMessageResponse> Send()
        {
            await using var db = f.NewDb();
            return await f.Service(db).SendAsync(conversation.Id, 1, request, default);
        }
        (await Task.WhenAll(Send(), Send())).Select(x => x.Id).Distinct().Should().ContainSingle();
        (await f.Documents.ReadAsync<AssistantMessage>(x => true, default)).Count.Should().Be(1);
        var next = await f.Service().SendAsync(conversation.Id, 1, new(Guid.NewGuid(), "thanks"), default);
        next.TurnSequence.Should().Be(2);
        await f.Processor().ProcessMessageAsync(next.Id, default);
        (await f.Service().GetMessageAsync(conversation.Id, next.Id, 1, default)).Status.Should().Be("Completed");
    }

    [AssistantPostgresFact]
    public async Task Handoff_cancels_inflight_generation_and_drops_late_answer()
    {
        await using var f = await AssistantTestFixture.CreateAsync(true);
        var conversation = await f.Service().CreateAsync(1, default);
        var message = await f.Service().SendAsync(conversation.Id, 1, new(Guid.NewGuid(), "policy?"), default);
        f.Provider.BeforeComplete = async () =>
        {
            await using var other = f.NewDb();
            await f.Service(other).HandoffAsync(conversation.Id, 1, new(true, "Help", "Need staff"), default);
        };
        await f.Processor().ProcessMessageAsync(message.Id, default);
        var result = await f.Service().GetMessageAsync(conversation.Id, message.Id, 1, default);
        result.Status.Should().Be("Cancelled");
        result.Answer.Should().BeNull();
    }

    [AssistantPostgresFact]
    public async Task Unclaimed_or_other_staff_cannot_reply_to_assistant_ticket()
    {
        await using var f = await AssistantTestFixture.CreateAsync(true);
        var conversation = await f.Service().CreateAsync(1, default);
        var handoff = await f.Service().HandoffAsync(conversation.Id, 1, new(true, "Help", "Help me"), default);
        var premature = () => f.Tickets().AddMessageAsync(handoff.TicketId!.Value, 3, true, new() { Message = "reply" });
        await premature.Should().ThrowAsync<AppException>();
        await f.Service().ClaimAsync(handoff.TicketId!.Value, 3, default);
        var other = () => f.Tickets().AddMessageAsync(handoff.TicketId.Value, 4, true, new() { Message = "reply" });
        await other.Should().ThrowAsync<AppException>();
        (await f.Db.TicketMessages.CountAsync()).Should().Be(1);
    }

    [AssistantPostgresFact]
    public async Task Failed_handoff_rolls_back_ticket_link_and_outbox_together()
    {
        await using var f = await AssistantTestFixture.CreateAsync(true);
        var conversation = await f.Service().CreateAsync(1, default);
        await f.Db.Database.ExecuteSqlRawAsync("ALTER TABLE assistant_notifications ADD CONSTRAINT test_reject_outbox CHECK (false)");
        var action = () => f.Service().HandoffAsync(conversation.Id, 1, new(true, "Help", "Help me"), default);
        await action.Should().ThrowAsync<DbUpdateException>();
        await using var verify = f.NewDb();
        (await verify.SupportTickets.CountAsync()).Should().Be(0);
        (await verify.TicketMessages.CountAsync()).Should().Be(0);
        ((await f.Documents.ReadAsync<AssistantConversation>(x => true, default)).Single()).TicketId.Should().BeNull();
        (await verify.AssistantNotifications.CountAsync()).Should().Be(0);
    }
}
