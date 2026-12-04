using System.Net.Http.Headers;
using System.Text;
using System.Text.Json;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.Logging;
using MoveVN.Application.Common.Errors;
using MoveVN.Application.Common.Exceptions;
using MoveVN.Application.Common.Interfaces;

namespace MoveVN.Infrastructure.Services;

public class VehicleRegistrationVerificationService : IVehicleRegistrationVerificationService
{
    private readonly MoveVN.Application.Modules.Documents.Interfaces.IDocumentImageStorage? _documents;
    private readonly IHttpClientFactory _httpClientFactory;
    private readonly IConfiguration _configuration;
    private readonly ILogger<VehicleRegistrationVerificationService> _logger;

    public VehicleRegistrationVerificationService(
        IHttpClientFactory httpClientFactory,
        IConfiguration configuration,
        ILogger<VehicleRegistrationVerificationService> logger, MoveVN.Application.Modules.Documents.Interfaces.IDocumentImageStorage? documents = null)
    {
        _httpClientFactory = httpClientFactory;
        _configuration = configuration;
        _logger = logger;
        _documents = documents;
    }

    public async Task<VehicleRegistrationVerificationResult> VerifyAsync(
        VehicleRegistrationVerificationRequest request,
        CancellationToken cancellationToken = default)
    {
        if (string.IsNullOrWhiteSpace(request.FileUrl))
            throw new ArgumentException("Vehicle document URL is required.", nameof(request));

        if (_documents is not null)
        {
            var image = await _documents.LoadAsync(null, request.FileUrl, cancellationToken);
            using var bytes = new MemoryStream(image.Content);
            var extension = image.ContentType == "image/png" ? ".png" : image.ContentType == "image/webp" ? ".webp" : ".jpg";
            return await VerifyFileAsync(request, bytes, "registration" + extension, cancellationToken);
        }
        using var downloadClient = _httpClientFactory.CreateClient();
        using var download = await downloadClient.GetAsync(request.FileUrl, HttpCompletionOption.ResponseHeadersRead, cancellationToken);
        download.EnsureSuccessStatusCode();
        await using var fileStream = await download.Content.ReadAsStreamAsync(cancellationToken);
        var fileName = Path.GetFileName(new Uri(request.FileUrl).AbsolutePath);
        return await VerifyFileAsync(request, fileStream, string.IsNullOrWhiteSpace(fileName) ? "vehicle-registration.jpg" : fileName, cancellationToken);
    }

    public async Task<VehicleRegistrationVerificationResult> VerifyFileAsync(
        VehicleRegistrationVerificationRequest request,
        Stream fileStream,
        string fileName,
        CancellationToken cancellationToken = default)
    {
        try
        {
            return await VerifyFileCoreAsync(request, fileStream, fileName, cancellationToken);
        }
        catch (OperationCanceledException) when (!cancellationToken.IsCancellationRequested)
        {
            _logger.LogWarning("Vehicle registration verification service timed out.");
            throw new AppException(ErrorCode.VEHICLE_DOCUMENT_VERIFICATION_FAILED);
        }
        catch (Exception ex) when (ex is HttpRequestException or JsonException or InvalidOperationException)
        {
            _logger.LogWarning("Vehicle registration verification service is unavailable or returned an invalid response.");
            throw new AppException(ErrorCode.VEHICLE_DOCUMENT_VERIFICATION_FAILED);
        }
    }

    private async Task<VehicleRegistrationVerificationResult> VerifyFileCoreAsync(
        VehicleRegistrationVerificationRequest request,
        Stream fileStream,
        string fileName,
        CancellationToken cancellationToken = default)
    {
        var baseUrl = _configuration["AI_VERIFICATION_BASE_URL"] ?? "http://127.0.0.1:8001";
        var apiKey = _configuration["AI_VERIFICATION_API_KEY"]
            ?? throw new InvalidOperationException("AI_VERIFICATION_API_KEY is not configured.");
        var timeoutSeconds = int.TryParse(_configuration["AI_VERIFICATION_TIMEOUT_SECONDS"], out var timeout) ? timeout : 60;

        using var httpClient = _httpClientFactory.CreateClient();
        httpClient.Timeout = TimeSpan.FromSeconds(timeoutSeconds);
        httpClient.DefaultRequestHeaders.Add("X-API-Key", apiKey);

        using var content = new MultipartFormDataContent();
        content.Add(new StringContent(request.ExpectedVehicleType, Encoding.UTF8), "expectedVehicleType");
        if (request.ExpectedLicensePlate is not null)
            content.Add(new StringContent(request.ExpectedLicensePlate, Encoding.UTF8), "expectedLicensePlate");
        if (request.ExpectedBrand is not null)
            content.Add(new StringContent(request.ExpectedBrand, Encoding.UTF8), "expectedBrand");
        if (request.ExpectedModel is not null)
            content.Add(new StringContent(request.ExpectedModel, Encoding.UTF8), "expectedModel");

        var imageContent = new StreamContent(fileStream);
        imageContent.Headers.ContentType = new MediaTypeHeaderValue(Path.GetExtension(fileName).ToLowerInvariant() switch
        {
            ".png" => "image/png",
            ".webp" => "image/webp",
            _ => "image/jpeg"
        });
        content.Add(imageContent, "file", fileName);
        using var response = await httpClient.PostAsync($"{baseUrl.TrimEnd('/')}/verify/vehicle-registration", content, cancellationToken);
        var responseBody = await response.Content.ReadAsStringAsync(cancellationToken);

        if (!response.IsSuccessStatusCode)
        {
            _logger.LogWarning("AI vehicle verification returned {StatusCode}", response.StatusCode);
            throw new HttpRequestException($"AI vehicle verification returned HTTP {response.StatusCode}");
        }

        var result = JsonSerializer.Deserialize<VehicleRegistrationVerificationResult>(
            responseBody,
            new JsonSerializerOptions { PropertyNameCaseInsensitive = true })
            ?? throw new InvalidOperationException("AI vehicle verification returned an empty response.");

        result.RawResponse = responseBody;
        return result;
    }
}
