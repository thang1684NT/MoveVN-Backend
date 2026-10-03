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
        return JsonSerializer.Deserialize<ConversationState>(row.StateJson, AgentJson.Options) ?? new();
    }
    public async Task SaveAsync(Guid id, long userId, ConversationState state, CancellationToken ct)
    {
        await using var tx = await documents.BeginAsync(ct);
        var row = await AssistantTransactions.ConversationAsync(db, documents, id, ct);
        AssistantTransactions.Owner(row, userId);
        if (row.Status != "BotActive") return;
        if (versions.TryGetValue(id, out var expected) && expected != row.StateVersion)
            throw new AppException(ErrorCode.ASSISTANT_CONFLICT);
        row.StateJson = JsonSerializer.Serialize(state, AgentJson.Options);
        row.StateVersion++;
        await db.SaveChangesAsync(ct);
        await tx.CommitAsync(ct);
        versions[id] = row.StateVersion;
    }
}
