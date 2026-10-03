using System.Net;
using System.Net.Http.Json;
using FluentAssertions;
using Microsoft.Extensions.Configuration;
using MoveVN.Application.Modules.Assistant;
using MoveVN.Infrastructure.Services.Assistant;

namespace MoveVN.Tests;

public class AssistantHttpClientTests
{
    [Fact]
    public async Task Unconfigured_provider_is_unavailable_without_network_call()
    {
        var factory = new Factory(_ => throw new Exception("Must not send"));
        var client = new HttpAssistantClient(factory, new ConfigurationBuilder().Build());
        var action = () => client.PlanAsync([new("user", "hello")], default);
        (await action.Should().ThrowAsync<AssistantProviderException>()).Which.Code.Should().Be("AI_UNAVAILABLE");
    }

    [Theory]
    [InlineData(503, "{}", "AI_PROVIDER_ERROR")]
    [InlineData(200, "not json", "AI_INVALID_RESPONSE")]
    [InlineData(200, "null", "AI_INVALID_RESPONSE")]
    public async Task Invalid_http_responses_map_to_explicit_errors(int status, string body, string expected)
    {
        var factory = new Factory(_ => new HttpResponseMessage((HttpStatusCode)status) { Content = new StringContent(body) });
        var action = () => Client(factory).PlanAsync([new("user", "hello")], default);
        (await action.Should().ThrowAsync<AssistantProviderException>()).Which.Code.Should().Be(expected);
    }

    [Fact]
    public async Task Contract_sends_server_key_and_returns_structured_plan()
    {
        var factory = new Factory(request =>
        {
            request.RequestUri!.AbsolutePath.Should().Be("/v1/assistant/plan");
            request.Headers.GetValues("X-API-Key").Should().ContainSingle().Which.Should().Be("test-only-key");
            return new HttpResponseMessage(HttpStatusCode.OK) { Content = JsonContent.Create(new AssistantPlan("policy", [])) };
        });
        (await Client(factory).PlanAsync([new("user", "hello")], default)).Query.Should().Be("policy");
    }

    [Fact]
    public async Task Oversized_body_is_rejected()
    {
        var factory = new Factory(_ => new HttpResponseMessage(HttpStatusCode.OK) { Content = new StringContent(new string('x', 262145)) });
        var action = () => Client(factory).PlanAsync([new("user", "hello")], default);
        (await action.Should().ThrowAsync<AssistantProviderException>()).Which.Code.Should().Be("AI_INVALID_RESPONSE");
    }

    private static HttpAssistantClient Client(IHttpClientFactory factory) => new(factory,
        new ConfigurationBuilder().AddInMemoryCollection(new Dictionary<string, string?>
        { ["Assistant:BaseUrl"] = "https://ai.test.invalid/v1", ["Assistant:ApiKey"] = "test-only-key" }).Build());
    private sealed class Factory(Func<HttpRequestMessage, HttpResponseMessage> response) : IHttpClientFactory
    {
        public HttpClient CreateClient(string name) => new(new Handler(response));
    }
    private sealed class Handler(Func<HttpRequestMessage, HttpResponseMessage> response) : HttpMessageHandler
    {
        protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken) => Task.FromResult(response(request));
    }
}
