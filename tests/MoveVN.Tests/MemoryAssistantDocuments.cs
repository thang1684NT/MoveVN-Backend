using System.Linq.Expressions;
using System.Text.Json;
using MoveVN.Infrastructure.Persistence.Mongo;

namespace MoveVN.Tests;

// Only service unit tests use this double. Transaction and index tests use a real replica set.
internal sealed class MemoryAssistantDocuments : IAssistantDocuments
{
    private readonly Dictionary<(string, Guid), (long Sequence, string Json)> rows = [];
    public bool FailWrites { get; set; }
    public Task<List<T>> ReadAsync<T>(Expression<Func<T, bool>> filter, CancellationToken ct, AssistantReadOptions? options = null) where T : class
    {
        lock (rows)
        {
            var query = rows.Where(x => x.Key.Item1 == MongoAssistantDocuments.Collection(typeof(T)))
            .Select(x => JsonSerializer.Deserialize<T>(x.Value.Json)!).Where(filter.Compile());
            if (options?.SortField != null)
                query = (options.Descending ? query.OrderByDescending(x => typeof(T).GetProperty(options.SortField)!.GetValue(x)) : query.OrderBy(x => typeof(T).GetProperty(options.SortField)!.GetValue(x)))
                    .ThenBy(x => typeof(T).GetProperty("Id")!.GetValue(x));
            return Task.FromResult(query.Skip(options?.Skip ?? 0).Take(options?.Limit ?? int.MaxValue).ToList());
        }
    }
    public Task ApplyAsync(long sequence, IReadOnlyList<AssistantDocumentChange> changes, CancellationToken ct)
    {
        if (FailWrites) throw new IOException("Simulated MongoDB failure");
        lock (rows)
        {
            foreach (var change in changes)
            {
                var id = JsonDocument.Parse(change.Json).RootElement.GetProperty("Id").GetGuid();
                var key = (change.Collection, id);
                if (sequence > 0 && rows.TryGetValue(key, out var previous) && previous.Sequence >= sequence) continue;
                rows[key] = (sequence, change.Json);
            }
            foreach (var change in changes)
            {
                using var json = JsonDocument.Parse(change.Json);
                var isConversation = change.Collection == MongoAssistantDocuments.Collection(typeof(MoveVN.Domain.Entities.AssistantConversation));
                if (!json.RootElement.TryGetProperty(isConversation ? "Id" : "ConversationId", out var id)) continue;
                var key = (MongoAssistantDocuments.Collection(typeof(MoveVN.Domain.Entities.AssistantConversation)), id.GetGuid());
                if (!rows.TryGetValue(key, out var existing)) continue;
                var conversation = JsonSerializer.Deserialize<MoveVN.Domain.Entities.AssistantConversation>(existing.Json)!;
                conversation.AppliedThroughSequence = Math.Max(conversation.AppliedThroughSequence, sequence);
                rows[key] = (existing.Sequence, JsonSerializer.Serialize(conversation));
            }
        }
        return Task.CompletedTask;
    }
}
