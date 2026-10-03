using System.Linq.Expressions;
using System.Text.Json;
using FluentAssertions;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Logging.Abstractions;
using MongoDB.Bson;
using MongoDB.Bson.Serialization;
using MoveVN.Application.Modules.Assistant;
using MoveVN.Domain.Entities;
using MoveVN.Infrastructure.Persistence.Mongo;
using MoveVN.Infrastructure.Services.Assistant;

namespace MoveVN.Tests;

public class AssistantStorageTests
{
    [Fact]
    public void Quote_hash_survives_bson_roundtrip_with_decimal_scale_and_offset_dates()
    {
        var start = DateTimeOffset.UtcNow.AddDays(2).ToOffset(TimeSpan.FromHours(7));
        var quote = new AssistantQuote("quote", 12, start, start.AddDays(2), 123456.00m, 0.00m, 0.001m,
            123455.999m, 20000.00m, 0m, 0m, DateTime.UtcNow.AddMinutes(10));
        var draft = new AssistantBookingDraft { QuoteJson = JsonSerializer.Serialize(quote) };
        var bson = MongoAssistantDocuments.ToBson(MongoAssistantDocuments.Change(draft));
        var restored = BsonSerializer.Deserialize<AssistantBookingDraft>(bson);
        BookingDraftService.QuoteHash(JsonSerializer.Deserialize<AssistantQuote>(restored.QuoteJson!)!)
            .Should().Be(BookingDraftService.QuoteHash(quote));
    }

    [Fact]
    public void Structured_json_preserves_decimal_uuid_null_and_unicode()
    {
        var row = new AssistantMessage { ConversationId = Guid.NewGuid(),
            ResultJson = """{"money":123456789012345678.123456789,"text":"Tiếng Việt","items":[null,true,7]}""" };
        var bson = MongoAssistantDocuments.ToBson(MongoAssistantDocuments.Change(row));
        bson["ResultJson"].IsBsonDocument.Should().BeTrue();
        bson["ResultJson"]["money"].BsonType.Should().Be(BsonType.Decimal128);
        bson["_id"].AsBsonBinaryData.SubType.Should().Be(BsonBinarySubType.UuidStandard);
        var read = BsonSerializer.Deserialize<AssistantMessage>(bson);
        read.Id.Should().Be(row.Id);
        read.ConversationId.Should().Be(row.ConversationId);
        using var json = JsonDocument.Parse(read.ResultJson!);
        json.RootElement.GetProperty("money").GetDecimal().Should().Be(123456789012345678.123456789m);
        json.RootElement.GetProperty("text").GetString().Should().Be("Tiếng Việt");
        read.Helpful.Should().BeNull();
    }

    [AssistantPostgresFact]
    public async Task Handoff_committed_before_mongo_failure_recovers_without_duplicate_business_writes()
    {
        await using var f = await AssistantTestFixture.CreateAsync(true);
        var conversation = await f.Service().CreateAsync(1, default);
        var faulty = new FaultingDocuments(f.Documents) { FailBefore = true };
        f.Documents = faulty;
        var handoff = await f.Service().HandoffAsync(conversation.Id, 1, new(true, "Help", "Need staff"), default);
        handoff.TicketId.Should().NotBeNull();
        (await f.Db.AssistantSyncEvents.CountAsync()).Should().Be(1);
        (await f.Db.SupportTickets.CountAsync()).Should().Be(1);
        (await f.Documents.ReadAsync<AssistantConversation>(x => x.Id == conversation.Id, default)).Single().TicketId.Should().BeNull();
        faulty.FailBefore = false;
        await using var retryDb = f.NewDb();
        var retry = await f.Service(retryDb).HandoffAsync(conversation.Id, 1, new(true, "Help", "Need staff"), default);
        retry.TicketId.Should().Be(handoff.TicketId);
        await f.Session(retryDb).SweepAsync(default);
        (await retryDb.SupportTickets.CountAsync()).Should().Be(1);
        (await retryDb.TicketMessages.CountAsync()).Should().Be(1);
        (await retryDb.AssistantSyncEvents.CountAsync()).Should().Be(0);
    }

    [AssistantPostgresFact]
    public async Task Crash_after_mongo_commit_replays_same_batch_and_preserves_feedback()
    {
        await using var f = await AssistantTestFixture.CreateAsync(true);
        var conversation = await f.Service().CreateAsync(1, default);
        var message = await f.Service().SendAsync(conversation.Id, 1, new(Guid.NewGuid(), "policy?"), default);
        await f.Processor().ProcessMessageAsync(message.Id, default);
        var faulty = new FaultingDocuments(f.Documents) { FailAfter = true };
        f.Documents = faulty;
        await f.Service().FeedbackAsync(conversation.Id, 1, new(message.Id, true), default);
        (await f.Db.AssistantSyncEvents.CountAsync()).Should().Be(1);
        faulty.FailAfter = false;
        await using var retryDb = f.NewDb();
        await f.Session(retryDb).SweepAsync(default);
        var stored = (await faulty.ReadAsync<AssistantMessage>(x => x.Id == message.Id, default)).Single();
        stored.Helpful.Should().BeTrue();
        stored.Status.Should().Be("Completed");
        (await retryDb.AssistantSyncEvents.CountAsync()).Should().Be(0);
    }

    [AssistantPostgresFact]
    public async Task Conversation_context_rejects_stale_version_and_mongo_indexes_reject_duplicate_client_id()
    {
        await using var f = await AssistantTestFixture.CreateAsync(true);
        var conversation = await f.Service().CreateAsync(1, default);
        await using var other = f.NewDb();
        var first = new ConversationContextStore(f.Db, f.Session());
        var second = new ConversationContextStore(other, f.Session(other));
        var state1 = await first.LoadAsync(conversation.Id, 1, default);
        var state2 = await second.LoadAsync(conversation.Id, 1, default);
        state1.LastIntent = "first";
        await first.SaveAsync(conversation.Id, 1, state1, default);
        await FluentActions.Awaiting(() => second.SaveAsync(conversation.Id, 1, state2, default)).Should().ThrowAsync<MoveVN.Application.Common.Exceptions.AppException>();
        var message = new AssistantMessage { ConversationId = conversation.Id };
        await f.Documents.ApplyAsync(0, [MongoAssistantDocuments.Change(message)], default);
        var duplicate = new AssistantMessage { ConversationId = conversation.Id, ClientMessageId = message.ClientMessageId };
        await FluentActions.Awaiting(() => f.Documents.ApplyAsync(0, [MongoAssistantDocuments.Change(duplicate)], default))
            .Should().ThrowAsync<MongoDB.Driver.MongoWriteException>();
    }

    internal sealed class FaultingDocuments(IAssistantDocuments inner) : IAssistantDocuments
    {
        public bool FailBefore { get; set; }
        public bool FailAfter { get; set; }
        public Task<List<T>> ReadAsync<T>(Expression<Func<T, bool>> filter, CancellationToken ct, AssistantReadOptions? options = null) where T : class => inner.ReadAsync(filter, ct, options);
        public async Task ApplyAsync(long sequence, IReadOnlyList<AssistantDocumentChange> changes, CancellationToken ct)
        {
            if (FailBefore) throw new IOException("Simulated pre-commit failure");
            await inner.ApplyAsync(sequence, changes, ct);
            if (FailAfter) throw new IOException("Simulated lost commit acknowledgement");
        }
    }
}
