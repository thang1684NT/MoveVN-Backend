using System.Net;
using System.Text;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.Logging.Abstractions;
using MoveVN.Infrastructure.Services;

namespace MoveVN.Tests;

public class NationalIdVerificationClientTests
{
    [Fact]
    public async Task PreVerifyAsync_ReturnsNullWhenAiServiceConnectionIsRefused()
    {
        var client = CreateClient(new ThrowingHandler());

        var result = await client.PreVerifyAsync([1, 2, 3], "national-id.jpg");

        Assert.Null(result);
    }

    [Fact]
    public async Task PreVerifyAsync_ParsesAiResponseWhenServiceIsAvailable()
    {
        var client = CreateClient(new ResponseHandler());

        var result = await client.PreVerifyAsync([1, 2, 3], "national-id.jpg");

        Assert.NotNull(result);
        Assert.True(result.Success);
        Assert.Equal("Pass", result.Recommendation);
        Assert.Equal("012345678901", result.NationalId);
    }

    private static NationalIdVerificationClient CreateClient(HttpMessageHandler handler)
    {
        var configuration = new ConfigurationBuilder().AddInMemoryCollection(new Dictionary<string, string?>
        {
            ["AI_VERIFICATION_BASE_URL"] = "http://python.test",
            ["AI_VERIFICATION_API_KEY"] = "test-key"
        }).Build();

        return new NationalIdVerificationClient(
            new TestHttpClientFactory(handler),
            configuration,
            NullLogger<NationalIdVerificationClient>.Instance);
    }

    private sealed class TestHttpClientFactory(HttpMessageHandler handler) : IHttpClientFactory
    {
        public HttpClient CreateClient(string name) => new(handler, disposeHandler: false);
    }

    private sealed class ThrowingHandler : HttpMessageHandler
    {
        protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken) =>
            Task.FromException<HttpResponseMessage>(new HttpRequestException("Connection refused"));
    }

    private sealed class ResponseHandler : HttpMessageHandler
    {
        protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken) =>
            Task.FromResult(new HttpResponseMessage(HttpStatusCode.OK)
            {
                Content = new StringContent(
                    "{\"valid\":true,\"recommendation\":\"Pass\",\"ocrConfidence\":0.98,\"extracted\":{\"nationalIdNumber\":\"012345678901\"}}",
                    Encoding.UTF8,
                    "application/json")
            });
    }
}
