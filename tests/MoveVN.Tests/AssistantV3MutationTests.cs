using FluentAssertions;
using Microsoft.AspNetCore.DataProtection;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Logging.Abstractions;
using MoveVN.Application.Common.Exceptions;
using MoveVN.Application.Modules.Assistant;
using MoveVN.Domain.Entities;
using MoveVN.Infrastructure.Persistence.Mongo;
using MoveVN.Infrastructure.Services.Assistant;

namespace MoveVN.Tests;

public class AssistantV3MutationTests
{
    [AssistantPostgresFact]
    public async Task Mongo_only_mutation_receipt_stays_committed_until_result_and_draft_project_atomically()
    {
        await using var fixture = await AssistantTestFixture.CreateAsync(true);
        var conversation = await fixture.Service().CreateAsync(1, default);
        var draftId = Guid.NewGuid();
        await fixture.Documents.ApplyAsync(0, [MongoAssistantDocuments.Change(new AssistantBookingDraft {
            Id = draftId, ConversationId = conversation.Id, UserId = 1, Version = 1, Status = "Collecting" })], default);
        var fault = new AssistantStorageTests.FaultingDocuments(fixture.Documents) { FailBefore = true };
        fixture.Documents = fault;
        var keys = new EphemeralDataProtectionProvider();
        var session = new AssistantDocumentSession(fixture.Db, fault, NullLogger<AssistantDocumentSession>.Instance,
            new AssistantOutboxPayloadProtector(keys));
        var store = new AssistantBusinessMutationStore(fixture.Db, session, keys);
        var operationId = Guid.NewGuid();
        await using (var transaction = await session.BeginAsync(default))
        {
            await session.LockAsync(conversation.Id, default);
            var draft = await session.SingleAsync<AssistantBookingDraft>(d => d.Id == draftId, default);
            draft.Version = 2; draft.Status = "ReadyToQuote";
            store.Complete(operationId, 1, conversation.Id, "draft.test", new { version = 1 }, new { draftVersion = 2 });
            await transaction.CommitAsync(default);
        }
        session.ProjectionPending.Should().BeTrue();
        var pending = await fixture.Db.AssistantOperationReceipts.AsNoTracking().SingleAsync(r => r.OperationId == operationId);
        pending.Status.Should().Be("Committed"); pending.CompletedAt.Should().BeNull(); pending.ResultJson.Should().BeNull();
        (await fault.ReadAsync<AssistantBookingDraft>(d => d.Id == draftId, default)).Single().Version.Should().Be(1);
        (await fault.ReadAsync<AssistantMutationResult>(r => r.Id == pending.ResultDocumentId!.Value, default)).Should().BeEmpty();
        var unavailable = await FluentActions.Awaiting(() => store.ReplayAsync<object>(operationId,1,conversation.Id,"draft.test",new { version = 1 },default))
            .Should().ThrowAsync<AssistantProviderException>();
        unavailable.Which.Code.Should().Be("AI_STATE_SYNC_PENDING");
        fault.FailBefore = false;
        var recovery = new AssistantDocumentSession(fixture.Db, fault, NullLogger<AssistantDocumentSession>.Instance,
            new AssistantOutboxPayloadProtector(keys));
        await recovery.SweepAsync(default);
        (await fixture.Db.AssistantOperationReceipts.AsNoTracking().SingleAsync(r => r.OperationId == operationId)).Status.Should().Be("Completed");
        (await fault.ReadAsync<AssistantBookingDraft>(d => d.Id == draftId, default)).Single().Version.Should().Be(2);
        var replay = await new AssistantBusinessMutationStore(fixture.Db,recovery,keys)
            .ReplayAsync<System.Text.Json.JsonElement>(operationId,1,conversation.Id,"draft.test",new { version = 1 },default);
        replay.Found.Should().BeTrue(); replay.Result.GetProperty("draftVersion").GetInt32().Should().Be(2);
        (await fixture.Db.AssistantSyncEvents.CountAsync()).Should().Be(0);
    }

    [Fact]
    public async Task Durable_mutation_replay_rejects_changed_payload_and_actor_and_keeps_result_in_Mongo()
    {
        await using var f = await AssistantTestFixture.CreateAsync();
        var conversation = await f.Service().CreateAsync(1, default);
        var operation = Guid.NewGuid();
        var provider = new EphemeralDataProtectionProvider();
        var session = f.Session();
        var store = new AssistantBusinessMutationStore(f.Db, session, provider);
        await using (var tx = await session.BeginAsync(default))
        {
            await session.LockAsync(conversation.Id, default);
            store.Complete(operation, 1, conversation.Id, "draft.test", new { seats = 4, version = 7 }, new { token = "private-confirmation" });
            await tx.CommitAsync(default);
        }
        f.Db.AssistantOperationReceipts.Single(r => r.OperationId == operation).ResultJson.Should().BeNull();
        f.Db.AssistantOperationReceipts.Single(r => r.OperationId == operation).ProjectionSequence.Should().BeGreaterThan(0);
        f.Db.AssistantOperationReceipts.Single(r => r.OperationId == operation).DraftVersion.Should().Be(7);
        var recovered = new AssistantBusinessMutationStore(f.Db, f.Session(), provider);
        var result = await recovered.ReplayAsync<System.Text.Json.JsonElement>(operation, 1, conversation.Id, "draft.test", new { seats = 4, version = 7 }, default);
        result.Found.Should().BeTrue(); result.Result.GetProperty("token").GetString().Should().Be("private-confirmation");
        await FluentActions.Awaiting(() => recovered.ReplayAsync<object>(operation, 1, conversation.Id, "draft.test", new { seats = 7, version = 7 }, default))
            .Should().ThrowAsync<AppException>();
        await FluentActions.Awaiting(() => recovered.ReplayAsync<object>(operation, 2, conversation.Id, "draft.test", new { seats = 4, version = 7 }, default))
            .Should().ThrowAsync<AppException>();
    }
}
