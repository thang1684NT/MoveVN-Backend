using System.Text.Json;
using MoveVN.Domain.Entities;
using Microsoft.EntityFrameworkCore;
using MoveVN.Application.Common.Errors;
using MoveVN.Application.Common.Exceptions;
using MoveVN.Application.Modules.Assistant;
using MoveVN.Infrastructure.Persistence;

namespace MoveVN.Infrastructure.Services.Assistant;

public sealed class ConversationContextStore(AppDbContext db, AssistantDocumentSession documents)
{
    private readonly Dictionary<Guid, int> versions = [];
    public async Task<ConversationState> LoadAsync(Guid id, long userId, CancellationToken ct)
    {
        var row = await documents.FindAsync<AssistantConversation>(x => x.Id == id && x.UserId == userId, ct)
            ?? throw new AppException(ErrorCode.NOT_FOUND);
        versions[id] = row.StateVersion;
        var state = JsonSerializer.Deserialize<ConversationState>(row.StateJson, AgentJson.Options) ?? new();
        if (AssistantTurnExecution.Current is { } turn) turn.StateContext = state;
        return state;
    }
    public async Task SaveAsync(Guid id, long userId, ConversationState state, CancellationToken ct)
    {
        await using var tx = await documents.BeginAsync(ct);
        var row = await AssistantTransactions.ConversationAsync(db, documents, id, ct);
        AssistantTransactions.Owner(row, userId);
        await documents.AssertTurnAsync(id, userId, ct);
        if (row.Status != "BotActive") return;
        if (versions.TryGetValue(id, out var expected) && expected != row.StateVersion)
            throw new AppException(ErrorCode.ASSISTANT_CONFLICT);
        var json = JsonSerializer.Serialize(state, AgentJson.Options);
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
