using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using Microsoft.Extensions.Configuration;
using MongoDB.Driver;
using MoveVN.Application.Modules.Assistant;
using MoveVN.Infrastructure.Persistence.Mongo;

namespace MoveVN.Infrastructure.Services.Assistant;

public sealed class AssistantAnswerCacheEntry
{
    public Guid Id { get; set; }
    public string Key { get; set; } = string.Empty;
    public string Locale { get; set; } = string.Empty;
    public string AnswerJson { get; set; } = string.Empty;
    public int SourceCount { get; set; }
    public DateTime CreatedAt { get; set; }
}

// Serves repeat pure-policy questions (no tools, no customer data) from a disposable
// Mongo collection so they skip plan + retrieval + completion + verify entirely.
// Sources are still re-checked on every read path (SourcesCurrentAsync), and the TTL
// bounds how long a policy edit may stay invisible to repeated identical questions.
public sealed class AssistantAnswerCache(MongoDbContext context, IAssistantDocuments documents, IConfiguration? configuration = null)
{
    public const string CollectionName = "assistant_answer_cache";
    // Do not serve answers generated under the old guide routing/validation rules.
    public const string ContractVersion = "vehicle-discovery-v4";
    private readonly bool enabled = configuration?.GetValue("Assistant:AnswerCache:Enabled", true) != false;
    private readonly TimeSpan ttl = TimeSpan.FromHours(configuration?.GetValue("Assistant:AnswerCache:TtlHours", 24) ?? 24);

    public static string Key(string question, string locale) => Convert.ToHexString(SHA256.HashData(
        Encoding.UTF8.GetBytes(ContractVersion + "\n" + locale + "\n" + AssistantInputPolicy.Fold(AssistantInputPolicy.Normalize(question)))));

    private static Guid IdFor(string key) => new(SHA256.HashData(Encoding.UTF8.GetBytes(CollectionName + ":" + key)).AsSpan(0, 16));

    public async Task<AssistantAnswer?> GetAsync(string question, string locale, CancellationToken ct)
    {
        if (!enabled) return null;
        var key = Key(question, locale);
        var rows = await documents.ReadAsync<AssistantAnswerCacheEntry>(x => x.Key == key, ct, new AssistantReadOptions(Limit: 1));
        if (rows.Count == 0 || rows[0].CreatedAt < DateTime.UtcNow - ttl) return null;
        try
        {
            // Entries are only stored after the evidence verifier approved the answer against
            // the listed sources, so restoring the flag keeps the original turn's guarantee
            // without a duplicate provider call. Source freshness is re-checked at every read.
            return JsonSerializer.Deserialize<AssistantAnswer>(rows[0].AnswerJson, AssistantService.Json)
                is { } answer ? answer with { PolicyVerified = true } : null;
        }
        catch (JsonException) { return null; }
    }

    public async Task PutAsync(string question, string locale, AssistantAnswer answer, CancellationToken ct)
    {
        if (!enabled) return;
        var key = Key(question, locale);
        var entry = new AssistantAnswerCacheEntry
        {
            Id = IdFor(key),
            Key = key,
            Locale = locale,
            AnswerJson = JsonSerializer.Serialize(answer, AssistantService.Json),
            SourceCount = answer.Sources.Count,
            CreatedAt = DateTime.UtcNow
        };
        var collection = context.Database.GetCollection<AssistantAnswerCacheEntry>(CollectionName, MongoAssistantDocuments.CollectionSettings);
        await collection.ReplaceOneAsync(x => x.Id == entry.Id, entry, new ReplaceOptions { IsUpsert = true }, cancellationToken: ct);
    }
}
