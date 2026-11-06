using System.Globalization;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using Microsoft.AspNetCore.DataProtection;
using Microsoft.EntityFrameworkCore;
using MoveVN.Application.Common.Errors;
using MoveVN.Application.Common.Exceptions;
using MoveVN.Application.Modules.Assistant;
using MoveVN.Domain.Entities;
using MoveVN.Infrastructure.Persistence;

namespace MoveVN.Infrastructure.Services.Assistant;

// Caller authorizes against current account/ownership and holds the conversation transaction.
public sealed class AssistantBusinessMutationStore(AppDbContext db, AssistantDocumentSession documents, IDataProtectionProvider protection)
{
    private readonly IDataProtector protector = protection.CreateProtector("MoveVN.Assistant.BusinessMutation.v3");
    public static string PayloadHash(object payload) => Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(
        Canonical(JsonSerializer.SerializeToElement(payload, AgentJson.Options)))));
    public string Protect(string json) => "dp:" + protector.Protect(json);
    public string Unprotect(string json) => json.StartsWith("dp:", StringComparison.Ordinal) ? protector.Unprotect(json[3..]) : json;

    public async Task<(bool Found, T? Result)> ReplayAsync<T>(Guid? operationId, long actorId, Guid conversationId,
        string kind, object payload, CancellationToken ct)
    {
        if (!operationId.HasValue) return (false, default);
        var row = await db.AssistantOperationReceipts.SingleOrDefaultAsync(r => r.OperationId == operationId.Value, ct);
        if (row == null) return (false, default);
        if (row.ActorId != actorId || row.ConversationId != conversationId || row.Kind != kind
            || row.PayloadHash != PayloadHash(payload)) throw new AppException(ErrorCode.ASSISTANT_CONFLICT);
        if (row.Status == "Committed") throw new AssistantProviderException("AI_STATE_SYNC_PENDING");
        if (row.Status != "Completed" || row.ResultDocumentId == null) throw new AppException(ErrorCode.ASSISTANT_CONFLICT);
        var result = await documents.FindAsync<AssistantMutationResult>(r => r.Id == row.ResultDocumentId.Value && r.ConversationId == conversationId, ct)
            ?? throw new AppException(ErrorCode.ASSISTANT_CONFLICT);
        return (true, JsonSerializer.Deserialize<T>(Unprotect(result.ProtectedResultJson), AgentJson.Options));
    }

    public void Complete<T>(Guid? operationId, long actorId, Guid conversationId, string kind, object payload, T result,
        long? resourceId = null)
    {
        if (!operationId.HasValue) return;
        var documentId = Guid.NewGuid();
        documents.Add(new AssistantMutationResult { Id = documentId, ConversationId = conversationId,
            ProtectedResultJson = Protect(JsonSerializer.Serialize(result, AgentJson.Options)) });
        db.AssistantOperationReceipts.Add(new AssistantOperationReceipt { OperationId = operationId.Value,
            ActorId = actorId, ConversationId = conversationId, Kind = kind, IdempotencyKey = operationId.Value.ToString("N"),
            PayloadHash = PayloadHash(payload), Status = "Committed",
            ResultDocumentId = documentId, ResourceId = resourceId, DraftVersion = ExpectedDraftVersion(payload) });
    }

    private static int? ExpectedDraftVersion(object payload)
    {
        var json = JsonSerializer.SerializeToElement(payload, AgentJson.Options);
        return json.ValueKind == JsonValueKind.Object && json.TryGetProperty("version", out var value)
            && value.ValueKind == JsonValueKind.Number && value.TryGetInt32(out var version) ? version : null;
    }

    private static string Canonical(JsonElement value) => value.ValueKind switch {
        JsonValueKind.Object => "{" + string.Join(",", value.EnumerateObject().OrderBy(p => p.Name, StringComparer.Ordinal)
            .Select(p => JsonSerializer.Serialize(p.Name) + ":" + Canonical(p.Value))) + "}",
        JsonValueKind.Array => "[" + string.Join(",", value.EnumerateArray().Select(Canonical)) + "]",
        JsonValueKind.Number when value.TryGetDecimal(out var number) => number.ToString("G29", CultureInfo.InvariantCulture),
        _ => value.GetRawText()
    };
}
