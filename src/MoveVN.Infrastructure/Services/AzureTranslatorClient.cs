using System.Net.Http.Json;
using System.Text.Json;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.Logging;
using MoveVN.Application.Common.Interfaces;

namespace MoveVN.Infrastructure.Services;

/// <summary>
/// Azure Translator (Text Translation API v3).
/// Key cấu hình qua env: AZURE_TRANSLATOR_KEY (bắt buộc), AZURE_TRANSLATOR_REGION (bắt buộc nếu
/// endpoint là cognitive.microsofttranslator.com), AZURE_TRANSLATOR_ENDPOINT (mặc định
/// https://api.cognitive.microsofttranslator.com), AZURE_TRANSLATOR_TIMEOUT_SECONDS (mặc định 20).
/// Không log key. Throw HttpRequestException/InvalidOperationException khi lỗi để caller map sang AppException.
/// </summary>
public class AzureTranslatorClient : IAzureTranslatorClient
{
    private static readonly JsonSerializerOptions JsonOptions = new()
    {
        PropertyNameCaseInsensitive = true
    };

    private readonly IHttpClientFactory _httpClientFactory;
    private readonly IConfiguration _configuration;
    private readonly ILogger<AzureTranslatorClient> _logger;

    public AzureTranslatorClient(
        IHttpClientFactory httpClientFactory,
        IConfiguration configuration,
        ILogger<AzureTranslatorClient> logger)
    {
        _httpClientFactory = httpClientFactory;
        _configuration = configuration;
        _logger = logger;
    }

    public bool IsConfigured => !string.IsNullOrWhiteSpace(Key);

    private string? Key => _configuration["AZURE_TRANSLATOR_KEY"];

    private string? Region => _configuration["AZURE_TRANSLATOR_REGION"];

    private string Endpoint =>
        (_configuration["AZURE_TRANSLATOR_ENDPOINT"] ?? "https://api.cognitive.microsofttranslator.com").TrimEnd('/');

    private int TimeoutSeconds =>
        int.TryParse(_configuration["AZURE_TRANSLATOR_TIMEOUT_SECONDS"], out var seconds) ? seconds : 20;

    public async Task<string> TranslateAsync(string text, string targetLanguage, string sourceLanguage = "vi", CancellationToken cancellationToken = default)
    {
        if (!IsConfigured)
        {
            throw new InvalidOperationException("Azure Translator is not configured (AZURE_TRANSLATOR_KEY).");
        }

        if (string.IsNullOrWhiteSpace(text))
        {
            throw new InvalidOperationException("Translator input text is empty.");
        }

        using var httpClient = _httpClientFactory.CreateClient();
        httpClient.BaseAddress = new Uri(Endpoint);
        httpClient.Timeout = TimeSpan.FromSeconds(TimeoutSeconds);

        var requestUri = $"/translate?api-version=3.0&from={Uri.EscapeDataString(sourceLanguage)}&to={Uri.EscapeDataString(targetLanguage)}";
        using var request = new HttpRequestMessage(HttpMethod.Post, requestUri)
        {
            Content = JsonContent.Create(new[] { new TranslatorInput { Text = text } })
        };
        request.Headers.Add("Ocp-Apim-Subscription-Key", Key);
        if (!string.IsNullOrWhiteSpace(Region))
        {
            request.Headers.Add("Ocp-Apim-Subscription-Region", Region);
        }

        using var response = await httpClient.SendAsync(request, cancellationToken);
        var responseBody = await response.Content.ReadAsStringAsync(cancellationToken);

        if (!response.IsSuccessStatusCode)
        {
            _logger.LogWarning("Azure Translator returned HTTP {StatusCode}: {Body}", (int)response.StatusCode, responseBody);
            throw new HttpRequestException($"Azure Translator returned HTTP {(int)response.StatusCode}.");
        }

        var parsed = JsonSerializer.Deserialize<List<AzureTranslationResult>>(responseBody, JsonOptions);
        var translated = parsed?.FirstOrDefault()?.Translations?.FirstOrDefault()?.Text?.Trim();
        if (string.IsNullOrWhiteSpace(translated))
        {
            throw new InvalidOperationException("Azure Translator returned an empty translation.");
        }

        return translated;
    }

    private sealed class TranslatorInput
    {
        public string Text { get; set; } = string.Empty;
    }

    private sealed class AzureTranslationResult
    {
        public List<AzureTranslationItem> Translations { get; set; } = [];
    }

    private sealed class AzureTranslationItem
    {
        public string Text { get; set; } = string.Empty;
        public string To { get; set; } = string.Empty;
    }
}
