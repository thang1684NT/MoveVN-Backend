using System.Diagnostics;
using System.Linq.Expressions;
using Microsoft.EntityFrameworkCore;
using MoveVN.Application.Modules.Assistant;
using MoveVN.Domain.Entities;
using MoveVN.Infrastructure.Persistence.Mongo;

namespace MoveVN.Tests;

public class AssistantPostCommitProjectionTests
{
    [Fact]
    public async Task Client_disconnect_after_commit_does_not_cancel_durable_projection()
    {
        await using var fixture = await AssistantTestFixture.CreateAsync();
        var conversation = await fixture.Service().CreateAsync(1, default);
        using var client = new CancellationTokenSource();
        var documents = new DelayedDocuments(fixture.Documents) { BeforeApply = client.Cancel };
        fixture.Documents = documents;

        var result = await fixture.Service().SendAsync(conversation.Id, 1,
            new(Guid.NewGuid(), "Thuê xe cần giấy tờ gì?"), client.Token);

        Assert.True(client.IsCancellationRequested);
        Assert.False(documents.ProjectionTokenWasCancelled);
        Assert.Equal("Queued", result.Status);
        Assert.NotEqual("Pending", result.ProjectionStatus);
        Assert.Equal(0, await fixture.Db.AssistantSyncEvents.CountAsync());
    }

    [Fact]
    public async Task Slow_projection_returns_pending_and_retry_keeps_the_original_message()
    {
        await using var fixture = await AssistantTestFixture.CreateAsync();
        var conversation = await fixture.Service().CreateAsync(1, default);
        var documents = new DelayedDocuments(fixture.Documents) { Slow = true };
        fixture.Documents = documents;
        var request = new SendAssistantMessageRequest(Guid.NewGuid(), "Thuê xe cần giấy tờ gì?");
        var timer = Stopwatch.StartNew();

        var accepted = await fixture.Service().SendAsync(conversation.Id, 1, request, default);

        Assert.True(timer.Elapsed < TimeSpan.FromSeconds(4.5), "A slow projection must not hold the HTTP acknowledgement indefinitely.");
        Assert.Equal("Queued", accepted.Status);
        Assert.Equal("Pending", accepted.ProjectionStatus);
        Assert.Equal(1, await fixture.Db.AssistantSyncEvents.CountAsync());
        Assert.Equal(1, await fixture.Db.AssistantOperationReceipts.CountAsync());

        documents.Slow = false;
        var replay = await fixture.Service().SendAsync(conversation.Id, 1, request, default);
        Assert.Equal(accepted.Id, replay.Id);
        Assert.Equal(0, await fixture.Db.AssistantSyncEvents.CountAsync());
        var messages = await documents.ReadAsync<AssistantMessage>(x => x.ConversationId == conversation.Id, default);
        Assert.Single(messages);
    }

    private sealed class DelayedDocuments(IAssistantDocuments inner) : IAssistantDocuments
    {
        public bool Slow { get; set; }
        public Action? BeforeApply { get; init; }
        public bool ProjectionTokenWasCancelled { get; private set; }

        public Task<List<T>> ReadAsync<T>(Expression<Func<T, bool>> filter, CancellationToken ct,
            AssistantReadOptions? options = null) where T : class => inner.ReadAsync(filter, ct, options);

        public Task<AssistantConversationSnapshot?> SnapshotAsync(Guid id, CancellationToken ct) => inner.SnapshotAsync(id, ct);

        public async Task ApplyAsync(long sequence, IReadOnlyList<AssistantDocumentChange> changes, CancellationToken ct)
        {
            BeforeApply?.Invoke();
            ProjectionTokenWasCancelled = ct.IsCancellationRequested;
            ct.ThrowIfCancellationRequested();
            if (Slow) await Task.Delay(TimeSpan.FromSeconds(12), ct);
            await inner.ApplyAsync(sequence, changes, ct);
        }
    }
}
