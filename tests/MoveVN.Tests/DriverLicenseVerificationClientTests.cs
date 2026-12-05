using System.Net;
using System.Text;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.Logging.Abstractions;
using MoveVN.Application.Common.Interfaces;
using MoveVN.Infrastructure.Services;

namespace MoveVN.Tests;

public class DriverLicenseVerificationClientTests
{
    [Fact]
    public async Task VerifyAsync_UploadsImageWithoutAccountName_AndReadsOcrResult()
    {
        using var handler = new ImageOnlyHandler();
        var configuration = new ConfigurationBuilder().AddInMemoryCollection(new Dictionary<string, string?>
        {
            ["AI_VERIFICATION_BASE_URL"] = "http://python.test",
            ["AI_VERIFICATION_API_KEY"] = "test-key"
        }).Build();
        var client = new DriverLicenseVerificationClient(
            new TestHttpClientFactory(handler), configuration,
            NullLogger<DriverLicenseVerificationClient>.Instance);
        using var image = new MemoryStream([1, 2, 3]);

        var result = await client.VerifyAsync(new DriverLicenseVerificationFileRequest
        {
            FileStream = image,
            FileName = "driver-license.jpg"
        });

        Assert.True(handler.Called);
        Assert.True(result.Valid);
        Assert.Equal("Pass", result.Recommendation);
        Assert.False(result.NameMatch.Provided);
        Assert.Null(result.NameMatch.Matched);
        Assert.Equal("NGUYỄN VĂN AN", result.Extracted.FullName);
        Assert.Equal("B", result.Extracted.LicenseClass);
    }

    private sealed class TestHttpClientFactory(HttpMessageHandler handler) : IHttpClientFactory
    {
        public HttpClient CreateClient(string name) => new(handler, disposeHandler: false);
    }

    private sealed class ImageOnlyHandler : HttpMessageHandler
    {
        public bool Called { get; private set; }

        protected override async Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken)
        {
            Called = true;
            Assert.Equal(HttpMethod.Post, request.Method);
            Assert.Equal("http://python.test/verify/driver-license-file", request.RequestUri!.AbsoluteUri);
            Assert.Equal("test-key", Assert.Single(request.Headers.GetValues("X-API-Key")));
            var content = Assert.IsType<MultipartFormDataContent>(request.Content);
            var image = Assert.Single(content);
            Assert.Equal("front_image", image.Headers.ContentDisposition!.Name!.Trim('"'));
            Assert.Equal("driver-license.jpg", image.Headers.ContentDisposition.FileName!.Trim('"'));
            Assert.Equal(new byte[] { 1, 2, 3 }, await image.ReadAsByteArrayAsync(cancellationToken));

            return new HttpResponseMessage(HttpStatusCode.OK)
            {
                Content = new StringContent(
                    """{"valid":true,"recommendation":"Pass","ocrConfidence":0.98,"extracted":{"fullName":"NGUYỄN VĂN AN","licenseClass":"B"},"nameMatch":{"provided":false}}""",
                    Encoding.UTF8, "application/json")
            };
        }
    }
}
