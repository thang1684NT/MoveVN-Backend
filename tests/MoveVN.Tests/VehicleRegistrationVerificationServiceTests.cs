using System.Net;
using System.Text;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.Logging.Abstractions;
using MoveVN.Application.Common.Interfaces;
using MoveVN.Infrastructure.Services;

namespace MoveVN.Tests;

public class VehicleRegistrationVerificationServiceTests
{
    [Fact]
    public async Task VerifyAsync_DownloadsStoredImageAndUploadsMultipartToPython()
    {
        var handler = new RecordingHandler();
        var configuration = new ConfigurationBuilder().AddInMemoryCollection(new Dictionary<string, string?>
        {
            ["AI_VERIFICATION_BASE_URL"] = "http://python.test",
            ["AI_VERIFICATION_API_KEY"] = "test-key"
        }).Build();
        var service = new VehicleRegistrationVerificationService(
            new TestHttpClientFactory(handler),
            configuration,
            NullLogger<VehicleRegistrationVerificationService>.Instance);

        var result = await service.VerifyAsync(new VehicleRegistrationVerificationRequest
        {
            ExpectedVehicleType = "Motorbike",
            ExpectedLicensePlate = "59X1-12345",
            ExpectedBrand = "Honda",
            ExpectedModel = "Winner X",
            FileUrl = "https://images.test/cavet.png"
        });

        Assert.Equal("NeedMoreInfo", result.Recommendation);
        Assert.Equal("https://images.test/cavet.png", handler.DownloadUrl);
        Assert.False(handler.DownloadHadApiKey);
        Assert.Equal("http://python.test/verify/vehicle-registration", handler.VerifyUrl);
        Assert.True(handler.VerifyHadApiKey);
        Assert.Equal("multipart/form-data", handler.VerifyContentType);
        Assert.Contains("name=file", handler.VerifyBody);
        Assert.Contains("cavet.png", handler.VerifyBody);
        Assert.Contains("name=expectedVehicleType", handler.VerifyBody);
        Assert.Contains("Motorbike", handler.VerifyBody);
        Assert.Contains("59X1-12345", handler.VerifyBody);
    }

    private sealed class TestHttpClientFactory(HttpMessageHandler handler) : IHttpClientFactory
    {
        public HttpClient CreateClient(string name) => new(handler, disposeHandler: false);
    }

    private sealed class RecordingHandler : HttpMessageHandler
    {
        public string? DownloadUrl { get; private set; }
        public bool DownloadHadApiKey { get; private set; }
        public string? VerifyUrl { get; private set; }
        public bool VerifyHadApiKey { get; private set; }
        public string? VerifyContentType { get; private set; }
        public string VerifyBody { get; private set; } = string.Empty;

        protected override async Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken)
        {
            if (request.Method == HttpMethod.Get)
            {
                DownloadUrl = request.RequestUri?.ToString();
                DownloadHadApiKey = request.Headers.Contains("X-API-Key");
                return new HttpResponseMessage(HttpStatusCode.OK)
                {
                    Content = new ByteArrayContent([1, 2, 3])
                };
            }

            VerifyUrl = request.RequestUri?.ToString();
            VerifyHadApiKey = request.Headers.Contains("X-API-Key");
            VerifyContentType = request.Content?.Headers.ContentType?.MediaType;
            VerifyBody = await request.Content!.ReadAsStringAsync(cancellationToken);
            return new HttpResponseMessage(HttpStatusCode.OK)
            {
                Content = new StringContent("{\"recommendation\":\"NeedMoreInfo\"}", Encoding.UTF8, "application/json")
            };
        }
    }
}
