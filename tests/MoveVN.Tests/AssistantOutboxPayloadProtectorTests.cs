using System.Text;
using FluentAssertions;
using Microsoft.AspNetCore.DataProtection;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Logging.Abstractions;
using MongoDB.Bson;
using MoveVN.Application.Modules.Assistant;
using MoveVN.Domain.Entities;
using MoveVN.Infrastructure.Persistence.Mongo;
using MoveVN.Infrastructure.Services.Assistant;

namespace MoveVN.Tests;

public class AssistantOutboxPayloadProtectorTests
{
    private const string EnvelopePrefix = "mvn-assistant-outbox:v1:";
    private const int MaximumBatchBytes = 1024 * 1024;
    private const int MaximumDocumentBytes = 256 * 1024;

    [Theory]
    [InlineData("[]")]
    [InlineData(" \r\n[{\"Collection\":\"assistant_messages\",\"Json\":\"{}\"}]\t")]
    public void Reader_preserves_legacy_plaintext_arrays_byte_for_byte(string legacy)
    {
        var protector = new AssistantOutboxPayloadProtector(new EphemeralDataProtectionProvider());
        protector.Unprotect(legacy).Should().Be(legacy);
    }

    [Fact]
    public void Versioned_payload_roundtrips_between_instances_with_the_same_key_ring()
    {
        var provider = new EphemeralDataProtectionProvider();
        var writer = new AssistantOutboxPayloadProtector(provider);
        var reader = new AssistantOutboxPayloadProtector(provider);
        const string payload = "[{\"Content\":\"Chào MoveVN 👋\",\"secret\":\"synthetic-private-value-12345\"}]";
        var protectedValue = writer.Protect(payload);
        protectedValue.Should().StartWith(EnvelopePrefix).And.NotContain("synthetic-private-value-12345");
        protectedValue.Should().NotBe(payload);
        reader.Unprotect(protectedValue).Should().Be(payload);
    }

    [Fact]
    public void Changed_ciphertext_fails_closed_instead_of_returning_partially_decoded_content()
    {
        var protector = new AssistantOutboxPayloadProtector(new EphemeralDataProtectionProvider());
        var original = protector.Protect("[{\"Content\":\"synthetic confidential text\"}]");
        var tampered = original.ToCharArray();
        var position = Math.Max(EnvelopePrefix.Length, tampered.Length / 2);
        tampered[position] = tampered[position] == 'A' ? 'B' : 'A';
        AssertSyncPending(() => protector.Unprotect(new string(tampered)));
    }

    [Fact]
    public void Missing_original_key_ring_fails_closed()
    {
        var value = new AssistantOutboxPayloadProtector(new EphemeralDataProtectionProvider()).Protect("[]");
        var differentKeys = new AssistantOutboxPayloadProtector(new EphemeralDataProtectionProvider());
        AssertSyncPending(() => differentKeys.Unprotect(value));
    }

    [Theory]
    [InlineData("mvn-assistant-outbox:v2:unknown")]
    [InlineData("mvn-assistant-outbox:v1:")]
    [InlineData("mvn-assistant-outbox:v1:not-valid-base64!!")]
    [InlineData("{}")]
    [InlineData("unrecognized-envelope")]
    public void Unknown_or_malformed_envelopes_never_downgrade_to_plaintext(string value)
    {
        var protector = new AssistantOutboxPayloadProtector(new EphemeralDataProtectionProvider());
        AssertSyncPending(() => protector.Unprotect(value));
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void Batch_limit_counts_UTF8_bytes_and_accepts_the_exact_boundary(bool multiByte)
    {
        var content = multiByte ? new string('é', (MaximumBatchBytes - 4) / 2) : new string('x', MaximumBatchBytes - 4);
        var payload = "[\"" + content + "\"]";
        Encoding.UTF8.GetByteCount(payload).Should().Be(MaximumBatchBytes);
        var protector = new AssistantOutboxPayloadProtector(new EphemeralDataProtectionProvider());
        protector.Unprotect(protector.Protect(payload)).Should().Be(payload);
        var tooLarge = () => protector.Protect(payload + " ");
        tooLarge.Should().Throw<AssistantProviderException>().Which.Code.Should().Be("AI_INPUT_TOO_LARGE");
    }

    [Fact]
    public async Task Exact_BSON_document_limit_commits_but_one_extra_byte_leaves_no_projection_or_outbox()
    {
        await using var fixture = await AssistantTestFixture.CreateAsync();
        var conversation = await fixture.Service().CreateAsync(1, default);
        var provider = new EphemeralDataProtectionProvider();
        var exact = TraceWithBsonSize(conversation.Id, MaximumDocumentBytes);
        var accepted = Session(fixture, provider);
        await using (var tx = await accepted.BeginAsync(default))
        {
            accepted.Add(exact);
            await tx.CommitAsync(default);
        }
        (await fixture.Documents.ReadAsync<AssistantTrace>(x => x.Id == exact.Id, default)).Should().ContainSingle();
        var oversized = TraceWithBsonSize(conversation.Id, MaximumDocumentBytes + 1);
        var rejected = Session(fixture, provider);
        await using (var tx = await rejected.BeginAsync(default))
        {
            rejected.Add(oversized);
            await FluentActions.Awaiting(() => tx.CommitAsync(default)).Should().ThrowAsync<InvalidOperationException>();
        }
        (await fixture.Documents.ReadAsync<AssistantTrace>(x => x.Id == oversized.Id, default)).Should().BeEmpty();
        (await fixture.Db.AssistantSyncEvents.CountAsync()).Should().Be(0);
    }

    [Fact]
    public async Task Aggregate_batch_limit_rejects_multiple_individually_valid_documents_atomically()
    {
        await using var fixture = await AssistantTestFixture.CreateAsync();
        var conversation = await fixture.Service().CreateAsync(1, default);
        var traces = Enumerable.Range(0,5).Select(_ => TraceWithBsonSize(conversation.Id, 230 * 1024)).ToList();
        var session = Session(fixture, new EphemeralDataProtectionProvider());
        await using (var tx = await session.BeginAsync(default))
        {
            foreach (var trace in traces) session.Add(trace);
            var failure = await FluentActions.Awaiting(() => tx.CommitAsync(default)).Should().ThrowAsync<AssistantProviderException>();
            failure.Which.Code.Should().Be("AI_INPUT_TOO_LARGE");
        }
        (await fixture.Documents.ReadAsync<AssistantTrace>(x => x.ConversationId == conversation.Id, default)).Should().BeEmpty();
        (await fixture.Db.AssistantSyncEvents.CountAsync()).Should().Be(0);
    }

    private static AssistantDocumentSession Session(AssistantTestFixture fixture, IDataProtectionProvider provider) =>
        new(fixture.Db, fixture.Documents, NullLogger<AssistantDocumentSession>.Instance, new AssistantOutboxPayloadProtector(provider));

    private static AssistantTrace TraceWithBsonSize(Guid conversationId, int bytes)
    {
        var trace = new AssistantTrace { ConversationId = conversationId, MessageId = Guid.NewGuid(), Tool = "size.probe" };
        var baseSize = MongoAssistantDocuments.ToBson(MongoAssistantDocuments.Change(trace)).ToBson().Length;
        trace.ResultSummary = new string('x', bytes - baseSize);
        MongoAssistantDocuments.ToBson(MongoAssistantDocuments.Change(trace)).ToBson().Length.Should().Be(bytes);
        return trace;
    }

    private static void AssertSyncPending(Func<string> read) =>
        read.Should().Throw<AssistantProviderException>().Which.Code.Should().Be("AI_STATE_SYNC_PENDING");
}
