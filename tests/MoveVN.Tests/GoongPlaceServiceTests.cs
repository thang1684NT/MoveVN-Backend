using System.Net;
using System.Text;
using FluentAssertions;
using Microsoft.Extensions.Configuration;
using MoveVN.Infrastructure.Services;

namespace MoveVN.Tests;

public class GoongPlaceServiceTests
{
    [Fact]
    public async Task Autocomplete_uses_correct_endpoint_and_api_key()
    {
        var factory = new Factory(request =>
        {
            request.RequestUri!.AbsolutePath.Should().Be("/Place/AutoComplete");
            request.RequestUri!.Query.Should().Contain("api_key=test-key").And.Contain("input=");
            return Json("{\"predictions\":[]}");
        });
        var result = await new GoongPlaceService(factory, Config()).AutocompleteAsync("Đà Nẵng", 5);
        result.Predictions.Should().BeEmpty();
    }

    [Fact]
    public async Task Detail_uses_correct_endpoint_and_maps_coordinates()
    {
        var factory = new Factory(request =>
        {
            request.RequestUri!.AbsolutePath.Should().Be("/Place/Detail");
            request.RequestUri!.Query.Should().Contain("place_id=p1");
            return Json("{\"result\":{\"place_id\":\"p1\",\"formatted_address\":\"Đà Nẵng\",\"name\":\"Thành phố Đà Nẵng\",\"geometry\":{\"location\":{\"lat\":16.07,\"lng\":108.22}}}}");
        });
        var result = await new GoongPlaceService(factory, Config()).GetDetailAsync("p1");
        result.PlaceId.Should().Be("p1");
        result.Latitude.Should().Be(16.07m);
        result.Longitude.Should().Be(108.22m);
    }

    private static IConfiguration Config() => new ConfigurationBuilder().AddInMemoryCollection(new Dictionary<string, string?>
    { ["GOONG_API_KEY"] = "test-key" }).Build();

    private static HttpResponseMessage Json(string body) => new(HttpStatusCode.OK) { Content = new StringContent(body, Encoding.UTF8, "application/json") };

    private sealed class Factory(Func<HttpRequestMessage, HttpResponseMessage> response) : IHttpClientFactory
    {
        public HttpClient CreateClient(string name) => new(new Handler(response));
    }

    private sealed class Handler(Func<HttpRequestMessage, HttpResponseMessage> response) : HttpMessageHandler
    {
        protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken) => Task.FromResult(response(request));
    }
}
