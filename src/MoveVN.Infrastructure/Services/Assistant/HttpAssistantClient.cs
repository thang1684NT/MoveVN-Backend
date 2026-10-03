using System.Net.Http.Json;
using System.Text.Json;
using Microsoft.Extensions.Configuration;
using MoveVN.Application.Modules.Assistant;

namespace MoveVN.Infrastructure.Services.Assistant;

public sealed class HttpAssistantClient(IHttpClientFactory factory, IConfiguration configuration)
    : IAssistantAiClient, IAssistantAgentClient
{
    public Task<AgentStep> StepAsync(AgentStepRequest request, CancellationToken ct) =>
        PostAsync<AgentStep>("assistant/step", request, ct);
    public Task<AssistantPlan> PlanAsync(IReadOnlyList<AssistantHistoryItem> history, CancellationToken ct) =>
        PostAsync<AssistantPlan>("assistant/plan", new { taskCode = "vehicle_chatbot", history }, ct);

    public async Task<AssistantCompletion> CompleteAsync(AssistantGenerationRequest request, CancellationToken ct)
    {
        var result = await PostAsync<AssistantCompletion>("assistant/complete",
            new { taskCode = "vehicle_chatbot", request.History, request.Sources, request.ToolResults }, ct);
        // Only the trusted request context permits greetings/clarifications without evidence.
        // Never accept an EvidenceFree flag from the model or discard fabricated citations.
        return result with { EvidenceFree = request.Sources.Count == 0 && request.ToolResults.Count == 0
            && result.Sources is { Count: 0 } };
    }

    public async Task<IReadOnlyList<AssistantRetrievalHit>> RetrieveAsync(string query,
        IReadOnlyList<AssistantPolicyDocument> documents, CancellationToken ct) =>
        await PostAsync<List<AssistantRetrievalHit>>("assistant/retrieve", new { query, limit = 6, documents }, ct);

    public async Task<IReadOnlyList<AssistantRetrievalHit>> RetrieveIndexedAsync(string query, CancellationToken ct) =>
        await PostAsync<List<AssistantRetrievalHit>>("assistant/retrieve", new { query, limit = 6, indexed = true }, ct);

    public Task<JsonElement> IndexPoliciesAsync(int afterId, CancellationToken ct) =>
        PostAsync<JsonElement>($"assistant/index/policies?after_id={afterId}", new { }, ct);

    private async Task<T> PostAsync<T>(string path, object body, CancellationToken ct)
    {
        var baseUrl = configuration["Assistant:BaseUrl"] ?? configuration["AI_SEARCH_BASE_URL"];
        var key = configuration["Assistant:ApiKey"] ?? configuration["AI_SEARCH_API_KEY"];
        if (!Uri.TryCreate(baseUrl, UriKind.Absolute, out var uri) || (uri.Scheme != "https" && !(uri.Scheme == "http" && uri.IsLoopback))
            || string.IsNullOrWhiteSpace(key))
            throw new AssistantProviderException("AI_UNAVAILABLE");
        using var client = factory.CreateClient("Assistant");
        client.BaseAddress = new Uri(baseUrl!.TrimEnd('/') + "/");
        client.Timeout = TimeSpan.FromSeconds(40);
        using var request = new HttpRequestMessage(HttpMethod.Post, path) { Content = JsonContent.Create(body) };
        request.Headers.Add("X-API-Key", key);
        try
        {
            using var response = await client.SendAsync(request, HttpCompletionOption.ResponseHeadersRead, ct);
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
                            "AI_INPUT_TOO_LARGE", "AI_INVALID_RESPONSE", "AI_INVALID_TOOL", "AI_INVALID_SOURCE", "AI_MISSING_SOURCES" }.Contains(detailCode))
                        code = detailCode;
                }
                catch (JsonException) { }
                throw new AssistantProviderException(code);
            }
            return await JsonSerializer.DeserializeAsync<T>(buffer, AssistantService.Json, ct)
                ?? throw new AssistantProviderException("AI_INVALID_RESPONSE");
        }
        catch (JsonException) { throw new AssistantProviderException("AI_INVALID_RESPONSE"); }
        catch (HttpRequestException) { throw new AssistantProviderException("AI_PROVIDER_ERROR"); }
    }
}
