using System.Net.Http.Json;
using System.Text.Json;
using Microsoft.Extensions.Configuration;
using MoveVN.Application.Modules.Assistant;

namespace MoveVN.Infrastructure.Services.Assistant;

public sealed class HttpAssistantClient(IHttpClientFactory factory, IConfiguration configuration)
    : IAssistantAiClient, IAssistantAgentClient, IAssistantEvidenceVerifier
{
    public Task<AgentStep> StepAsync(AgentStepRequest request, CancellationToken ct) =>
        PostAsync<AgentStep>("assistant/step", request with { Messages = AssistantHistoryWindow.Compact(request.Messages, 7) }, ct);
    public Task<AssistantPlan> PlanAsync(IReadOnlyList<AssistantHistoryItem> history, CancellationToken ct) =>
        PostAsync<AssistantPlan>("assistant/plan", new { taskCode = "vehicle_chatbot", history = AssistantHistoryWindow.Compact(history),
            currentUtc = AssistantTurnExecution.Current?.AcceptedAt ?? DateTime.UtcNow,
            state = AssistantTurnExecution.Current?.StateContext, replyLocale = AssistantLanguage.Current }, ct);

    public async Task<AssistantCompletion> CompleteAsync(AssistantGenerationRequest request, CancellationToken ct)
    {
        var result = await PostAsync<AssistantCompletion>("assistant/complete",
            new { taskCode = "vehicle_chatbot", history = AssistantHistoryWindow.Compact(request.History), request.Sources, request.ToolResults,
                state = AssistantTurnExecution.Current?.StateContext, replyLocale = AssistantLanguage.Current }, ct,
            (response, completion) => completion with {
                SafeRefusal = response.Headers.TryGetValues("X-Assistant-Response-Kind", out var kinds)
                    && kinds.Count() == 1 && kinds.First() == "safe_refusal",
                VerificationDigest = response.Headers.TryGetValues("X-Assistant-Verified-Digest", out var values)
                    && values.Count() == 1 && values.First() is { Length: 64 } digest
                    && digest.All(c => c is >= '0' and <= '9' or >= 'a' and <= 'f') ? digest : null });
        // Only the trusted request context permits greetings/clarifications without evidence.
        // Never accept an EvidenceFree flag from the model or discard fabricated citations.
        return result with { EvidenceFree = request.Sources.Count == 0 && request.ToolResults.Count == 0
            && result.Sources is { Count: 0 } && request.History.Count > 0
            && AssistantInputPolicy.SmallTalk(request.History.Last().Content) != null };
    }

    public async Task<IReadOnlyList<AssistantRetrievalHit>> RetrieveAsync(string query,
        IReadOnlyList<AssistantPolicyDocument> documents, CancellationToken ct) =>
        await PostAsync<List<AssistantRetrievalHit>>("assistant/retrieve", new { query, limit = 6, documents, replyLocale = AssistantLanguage.Current }, ct);

    public async Task<IReadOnlyList<AssistantRetrievalHit>> RetrieveIndexedAsync(string query, CancellationToken ct) =>
        await PostAsync<List<AssistantRetrievalHit>>("assistant/retrieve", new { query, limit = 6, indexed = true, replyLocale = AssistantLanguage.Current }, ct);

    public Task<JsonElement> IndexPoliciesAsync(int afterId, CancellationToken ct) =>
        PostAsync<JsonElement>($"assistant/index/policies?after_id={afterId}", new { }, ct);

    public Task<JsonElement> IndexPolicyPageAsync(int pageId, CancellationToken ct) =>
        PostAsync<JsonElement>($"assistant/index/policies/{pageId}", new { }, ct);

    public Task<AssistantVerification> VerifyAsync(string content, IReadOnlyList<AssistantSource> sources, CancellationToken ct) =>
        PostAsync<AssistantVerification>("assistant/verify", new { question = AssistantTurnExecution.Current?.LatestMessage,
            content, sources, replyLocale = AssistantLanguage.Current }, ct);

    private async Task<T> PostAsync<T>(string path, object body, CancellationToken ct,
        Func<HttpResponseMessage, T, T>? enrich = null)
    {
        var baseUrl = configuration["Assistant:BaseUrl"] ?? configuration["AI_SEARCH_BASE_URL"];
        var key = configuration["Assistant:ApiKey"] ?? configuration["AI_SEARCH_API_KEY"];
        if (!Uri.TryCreate(baseUrl, UriKind.Absolute, out var uri) || (uri.Scheme != "https" && !(uri.Scheme == "http" && uri.IsLoopback))
            || string.IsNullOrWhiteSpace(key))
            throw new AssistantProviderException("AI_UNAVAILABLE");
        using var client = factory.CreateClient("Assistant");
        client.BaseAddress = new Uri(baseUrl!.TrimEnd('/') + "/");
        var totalRemaining = AssistantTurnExecution.Current?.RemainingMs ?? 40000;
        var cap = path switch { "assistant/plan" => 18000, "assistant/retrieve" => 6000,
            "assistant/step" => 15000, "assistant/complete" => 10000, "assistant/verify" => 3000, _ => 40000 };
        var reserve = path switch { "assistant/plan" or "assistant/retrieve" => 18000,
            "assistant/step" when body is AgentStepRequest { ForceFinal: false } => 18000,
            "assistant/step" or "assistant/complete" => 8000, "assistant/verify" => 5000, _ => 0 };
        var remaining = AssistantTurnExecution.Current == null ? cap : Math.Min(cap, totalRemaining - reserve);
        if (reserve >= 18000 && AssistantTurnExecution.Current is { } reasoning) remaining = Math.Min(remaining, reasoning.ReasoningRemainingMs);
        if (remaining <= 0) throw new AssistantProviderException("AI_TIMEOUT");
        client.Timeout = TimeSpan.FromMilliseconds(Math.Max(1, Math.Min(40000, remaining)));
        var sanitized = System.Text.Json.Nodes.JsonNode.Parse(JsonSerializer.Serialize(body, AssistantService.Json));
        RedactContext(sanitized);
        using var request = new HttpRequestMessage(HttpMethod.Post, path) { Content = JsonContent.Create(sanitized) };
        var chatEndpoint = path is "assistant/plan" or "assistant/complete" or "assistant/verify" or "assistant/step" or "assistant/understand";
        var callsRemaining = AssistantTurnExecution.Current?.RemainingModelCalls ?? 6;
        var allocation = chatEndpoint ? Math.Min(callsRemaining, path switch {
            "assistant/plan" or "assistant/understand" => 2, "assistant/verify" => 2,
            "assistant/step" => 2, _ => 4 }) : 0;
        if (chatEndpoint && allocation == 0) throw new AssistantProviderException("AI_CALL_BUDGET_EXCEEDED");
        request.Headers.Add("X-Assistant-Calls-Remaining", allocation.ToString(System.Globalization.CultureInfo.InvariantCulture));
        request.Headers.Add("X-API-Key", key);
        request.Headers.Add("X-Assistant-Budget-Ms", Math.Max(1, Math.Min(60000, remaining)).ToString(System.Globalization.CultureInfo.InvariantCulture));
        if (AssistantTurnExecution.Current is { } turn)
        {
            request.Headers.Add("X-Assistant-Request-Id", turn.MessageId.ToString("N"));
            request.Headers.Add("X-Assistant-Accepted-At", DateTime.SpecifyKind(turn.AcceptedAt, DateTimeKind.Utc).ToString("O", System.Globalization.CultureInfo.InvariantCulture));
        }
        var received = false;
        try
        {
            using var response = await client.SendAsync(request, HttpCompletionOption.ResponseHeadersRead, ct);
            received = true;
            AssistantTurnExecution.Current?.RecordUsage(response, allocation);
            // Bound the body before deserialization; do not log provider bodies or credentials.
            await using var stream = await response.Content.ReadAsStreamAsync(ct);
            using var buffer = new MemoryStream();
            var chunk = new byte[8192];
            int read;
            while ((read = await stream.ReadAsync(chunk, ct)) > 0)
            {
                if (buffer.Length + read > 256 * 1024) throw new AssistantProviderException("AI_INVALID_RESPONSE");
                buffer.Write(chunk, 0, read);
            }
            buffer.Position = 0;
            if (!response.IsSuccessStatusCode)
            {
                var code = response.StatusCode switch
                {
                    System.Net.HttpStatusCode.Unauthorized or System.Net.HttpStatusCode.Forbidden => "AI_INVALID_KEY",
                    System.Net.HttpStatusCode.TooManyRequests => "AI_RATE_LIMITED",
                    System.Net.HttpStatusCode.GatewayTimeout => "AI_TIMEOUT",
                    _ => "AI_PROVIDER_ERROR"
                };
                // Only propagate known codes, never provider error text or credentials.
                try
                {
                    using var error = JsonDocument.Parse(buffer);
                    if (error.RootElement.ValueKind == JsonValueKind.Object
                        && error.RootElement.TryGetProperty("detail", out var detail) && detail.ValueKind == JsonValueKind.String
                        && detail.GetString() is string detailCode
                        && new[] { "AI_UNAVAILABLE", "AI_INVALID_KEY", "AI_RATE_LIMITED", "AI_TIMEOUT", "AI_PROVIDER_ERROR",
                            "AI_INPUT_TOO_LARGE", "AI_INVALID_RESPONSE", "AI_INVALID_TOOL", "AI_INVALID_SOURCE", "AI_MISSING_SOURCES", "AI_NO_EVIDENCE",
                            "AI_POLICY_CONFLICT", "AI_RETRIEVAL_UNAVAILABLE", "AI_EMBEDDING_UNAVAILABLE", "AI_REQUEST_REJECTED", "AI_TOOLS_UNSUPPORTED", "AI_CALL_BUDGET_EXCEEDED" }.Contains(detailCode))
                        code = detailCode;
                }
                catch (JsonException) { }
                throw new AssistantProviderException(code);
            }
            var result = await JsonSerializer.DeserializeAsync<T>(buffer, AssistantService.Json, ct)
                ?? throw new AssistantProviderException("AI_INVALID_RESPONSE");
            return enrich == null ? result : enrich(response, result);
        }
        catch (JsonException) { throw new AssistantProviderException("AI_INVALID_RESPONSE"); }
        catch (HttpRequestException) { throw new AssistantProviderException("AI_PROVIDER_ERROR"); }
        finally { if (!received) { AssistantTurnExecution.Current?.RecordUsage(0, false); AssistantTurnExecution.Current?.RecordUnknownCalls(allocation); } }
    }

    private static void RedactContext(System.Text.Json.Nodes.JsonNode? node)
    {
        if (node is System.Text.Json.Nodes.JsonObject obj)
        {
            var publicCms = obj.ContainsKey("id") && obj.ContainsKey("version")
                && obj["policyScope"] is System.Text.Json.Nodes.JsonValue scope
                && scope.TryGetValue<string>(out var scopeName) && scopeName == "public";
            foreach (var key in obj.Select(x => x.Key).ToArray())
            {
                // These are verified public CMS snapshots, not customer data.
                // Redacting an official email or a run of digits in its hash
                // changes the excerpt/receipt and causes false stale-source errors.
                if (publicCms && key is "excerpt" or "content" or "contentHash" or "title" or "slug" or "policyKey") continue;
                var normalized = new string(key.Where(char.IsLetterOrDigit).Select(char.ToLowerInvariant).ToArray());
                if (new[] { "apikey", "password", "secret", "confirmtoken", "checkouturl", "qrcode", "phone", "phonenumber", "email", "nationalid", "licenseplate" }.Contains(normalized))
                { obj.Remove(key); continue; }
                if (obj[key] is System.Text.Json.Nodes.JsonValue value && value.TryGetValue<string>(out var text)) obj[key] = AssistantInputPolicy.Redact(text);
                else RedactContext(obj[key]);
            }
        }
        else if (node is System.Text.Json.Nodes.JsonArray array)
            for (var i = 0; i < array.Count; i++)
                if (array[i] is System.Text.Json.Nodes.JsonValue value && value.TryGetValue<string>(out var text)) array[i] = AssistantInputPolicy.Redact(text);
                else RedactContext(array[i]);
    }
}
