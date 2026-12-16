using System.Text.Json;
using MoveVN.Domain.Entities;
using Microsoft.EntityFrameworkCore;
using MoveVN.Application.Common.Errors;
using MoveVN.Application.Common.Exceptions;
using MoveVN.Application.Modules.Assistant;
using MoveVN.Infrastructure.Persistence;

namespace MoveVN.Infrastructure.Services.Assistant;

public sealed class ConversationContextStore(AppDbContext db, AssistantDocumentSession documents) : IAssistantConversationStateReader
{
    private readonly Dictionary<Guid, int> versions = [];
    public async Task<ConversationState> LoadAsync(Guid id, long userId, CancellationToken ct)
    {
        var row = await documents.FindAsync<AssistantConversation>(x => x.Id == id && x.UserId == userId, ct)
            ?? throw new AppException(ErrorCode.NOT_FOUND);
        versions[id] = row.StateVersion;
        var state = JsonSerializer.Deserialize<ConversationState>(row.StateJson, AgentJson.Options) ?? new();
        state.ReplyLocale = AssistantTurnExecution.Current?.ReplyLocale ?? row.ReplyLocale ?? state.ReplyLocale;
        if (AssistantTurnExecution.Current is { } turn) turn.StateContext = state;
        return state;
    }
    public async Task SaveAsync(Guid id, long userId, ConversationState state, CancellationToken ct)
    {
        var json = JsonSerializer.Serialize(state, AgentJson.Options);
        // Fast path: two SaveAsync calls run per turn, and small talk usually changes nothing.
        // Serializing + a plain read must not cost a SQL transaction, an advisory lock and
        // two Mongo snapshot transactions just to reach the existing no-op early return.
        var current = await documents.FindAsync<AssistantConversation>(x => x.Id == id, ct)
            ?? throw new AppException(ErrorCode.NOT_FOUND);
        AssistantTransactions.Owner(current, userId);
        if (current.Status != "BotActive" || current.StateJson == json) return;
        await using var tx = await documents.BeginAsync(ct);
        var row = await AssistantTransactions.ConversationAsync(db, documents, id, ct);
        AssistantTransactions.Owner(row, userId);
        await documents.AssertTurnAsync(id, userId, ct);
        if (row.Status != "BotActive") return;
        if (versions.TryGetValue(id, out var expected) && expected != row.StateVersion)
            throw new AppException(ErrorCode.ASSISTANT_CONFLICT);
        if (row.StateJson == json) return;
        row.StateJson = json;
        row.StateVersion++;
        await db.SaveChangesAsync(ct);
        await tx.CommitAsync(ct);
        versions[id] = row.StateVersion;
        AssistantTurnExecution.Current?.AdvanceStateVersion(row.StateVersion);
        if (AssistantTurnExecution.Current is { } turn) turn.StateContext = state;
    }
}
