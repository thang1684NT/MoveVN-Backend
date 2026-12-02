using System.Net.Http.Json;
using System.Text.Json;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.Logging;
using MoveVN.Application.Common.Interfaces;
using MoveVN.Application.Modules.Ai.DTOs;
using MoveVN.Infrastructure.Services.Assistant;

namespace MoveVN.Infrastructure.Services;

public class AiVehicleSearchClient : IAiVehicleSearchClient
{
    private static readonly JsonSerializerOptions JsonOptions = new()
    {
        PropertyNameCaseInsensitive = true
    };

    private readonly IHttpClientFactory _httpClientFactory;
    private readonly IConfiguration _configuration;
    private readonly ILogger<AiVehicleSearchClient> _logger;

    public AiVehicleSearchClient(
        IHttpClientFactory httpClientFactory,
        IConfiguration configuration,
        ILogger<AiVehicleSearchClient> logger)
    {
        _httpClientFactory = httpClientFactory;
        _configuration = configuration;
        _logger = logger;
    }

    public Task<AiParsedVehicleQuery> ParseVehicleQueryAsync(
        string query,
        CancellationToken cancellationToken = default)
    {
        return PostAsync<object, AiParsedVehicleQuery>(
            "/ai/query/parse",
            new { query },
            cancellationToken);
    }

    public Task<AiVehicleSearchResponse> SearchVehiclesAsync(
        AiVehicleSearchRequest request,
        CancellationToken cancellationToken = default)
    {
        return PostAsync<AiVehicleSearchRequest, AiVehicleSearchResponse>(
            "/ai/search/vehicles",
            request,
            cancellationToken);
    }

    public Task<AiModelTestResponse> TestModelAsync(
        AiModelTestRequest request,
        CancellationToken cancellationToken = default)
    {
        return PostAsync<AiModelTestRequest, AiModelTestResponse>(
            "/ai/admin/models/test",
            request,
            cancellationToken);
    }

    public Task<AiVehicleReindexResponse> ReindexVehicleAsync(
        long vehicleId,
        CancellationToken cancellationToken = default)
    {
        return PostAsync<object, AiVehicleReindexResponse>(
            $"/ai/vehicles/{vehicleId}/reindex",
            new { },
            cancellationToken);
    }

    public Task<AiVehicleBatchReindexResponse> ReindexVehiclesAsync(
        AiVehicleBatchReindexRequest request,
        CancellationToken cancellationToken = default)
    {
        request.Limit = Math.Clamp(request.Limit, 1, 500);
        return PostAsync<AiVehicleBatchReindexRequest, AiVehicleBatchReindexResponse>(
            "/ai/vehicles/reindex-batch",
            request,
            cancellationToken);
    }

    public Task<AiVehicleDescriptionSuggestionResponse> GenerateVehicleDescriptionAsync(
        AiVehicleDescriptionSuggestionRequest request,
        CancellationToken cancellationToken = default)
    {
        return PostAsync<AiVehicleDescriptionSuggestionRequest, AiVehicleDescriptionSuggestionResponse>(
            "/ai/vehicles/description-suggestion",
            request,
            cancellationToken);
    }

    public async Task<AiHealthResponse> GetHealthAsync(CancellationToken cancellationToken = default)
    {
        using var httpClient = CreateHttpClient();
        using var response = await httpClient.GetAsync("/ai/admin/health", cancellationToken);
        var responseBody = await response.Content.ReadAsStringAsync(cancellationToken);

        if (!response.IsSuccessStatusCode)
        {
            _logger.LogWarning("AI health returned {StatusCode}: {Body}", response.StatusCode, responseBody);
            throw new HttpRequestException($"AI health returned HTTP {response.StatusCode}: {responseBody}");
        }

        return JsonSerializer.Deserialize<AiHealthResponse>(responseBody, JsonOptions)
            ?? throw new InvalidOperationException("AI health returned an empty response.");
    }

    private async Task<TResponse> PostAsync<TRequest, TResponse>(
        string path,
        TRequest request,
        CancellationToken cancellationToken)
    {
        using var httpClient = CreateHttpClient();
        var turn = AssistantTurnExecution.Current;
        var measuredSearch = turn != null && path is "/ai/search/vehicles" or "/ai/query/parse";
        var allocatedCalls = measuredSearch ? Math.Min(2, Math.Max(0, turn!.RemainingModelCalls - 2)) : 0;
        if (measuredSearch)
        {
            httpClient.DefaultRequestHeaders.Add("X-Assistant-Request-Id", turn!.MessageId.ToString("N"));
            httpClient.DefaultRequestHeaders.Add("X-Assistant-Calls-Remaining", allocatedCalls.ToString(System.Globalization.CultureInfo.InvariantCulture));
        }
        HttpResponseMessage response;
        try { response = await httpClient.PostAsJsonAsync(path, request, cancellationToken); }
        catch { if (measuredSearch) { turn!.RecordUsage(0, false); turn.RecordUnknownCalls(allocatedCalls); } throw; }
        using var responseLifetime = response;
        if (measuredSearch) turn!.RecordUsage(response, allocatedCalls);
        var responseBody = await response.Content.ReadAsStringAsync(cancellationToken);

        if (!response.IsSuccessStatusCode)
        {
            _logger.LogWarning("AI service {Path} returned {StatusCode}: {Body}", path, response.StatusCode, responseBody);
            throw new HttpRequestException($"AI service {path} returned HTTP {response.StatusCode}: {responseBody}");
        }

        return JsonSerializer.Deserialize<TResponse>(responseBody, JsonOptions)
            ?? throw new InvalidOperationException($"AI service {path} returned an empty response.");
    }

    private HttpClient CreateHttpClient()
    {
        var baseUrl = _configuration["AI_SEARCH_BASE_URL"]
            ?? _configuration["AI_VERIFICATION_BASE_URL"]
            ?? _configuration["PYTHON_API_BASE_URL"]
            ?? "http://127.0.0.1:8001";
        var apiKey = _configuration["AI_SEARCH_API_KEY"]
            ?? _configuration["AI_VERIFICATION_API_KEY"];
        var timeoutSeconds = int.TryParse(_configuration["AI_SEARCH_TIMEOUT_SECONDS"], out var timeout) ? timeout : 30;

        var httpClient = _httpClientFactory.CreateClient();
        httpClient.BaseAddress = new Uri(baseUrl.TrimEnd('/'));
        httpClient.Timeout = TimeSpan.FromSeconds(timeoutSeconds);

        if (!string.IsNullOrWhiteSpace(apiKey))
        {
            httpClient.DefaultRequestHeaders.Add("X-API-Key", apiKey);
        }

        return httpClient;
    }
}
