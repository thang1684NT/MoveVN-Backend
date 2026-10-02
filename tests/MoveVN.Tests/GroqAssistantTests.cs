using System.Net;
using System.Net.Http.Json;
using System.Text.Json;
using FluentAssertions;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Configuration;
using MoveVN.Application.Modules.Assistant;
using MoveVN.Domain.Entities;
using MoveVN.Infrastructure.Services.Assistant;

namespace MoveVN.Tests;

public class GroqAssistantTests
{
    [Fact]
    public async Task Uses_groq_bearer_and_json_mode_without_exposing_key_in_body()
    {
        var handler = new Handler(async request =>
        {
            request.RequestUri!.ToString().Should().Be("https://api.groq.com/openai/v1/chat/completions");
            request.Headers.Authorization!.Scheme.Should().Be("Bearer");
            request.Headers.Authorization.Parameter.Should().Be("test-key");
            var body = await request.Content!.ReadAsStringAsync();
            body.Should().NotContain("test-key");
            using var json = JsonDocument.Parse(body);
            json.RootElement.GetProperty("model").GetString().Should().Be("llama-3.3-70b-versatile");
            json.RootElement.GetProperty("response_format").GetProperty("type").GetString().Should().Be("json_object");
            return Response("{\"query\":\"giay to\",\"tools\":[]}");
        });
        var result = await Client(handler).PlanAsync([new("user", "Giay to?")], default);
        result.Query.Should().Be("giay to");
    }

    [Theory]
    [InlineData(401, "AI_INVALID_KEY")]
    [InlineData(403, "AI_INVALID_KEY")]
    [InlineData(429, "AI_RATE_LIMITED")]
    [InlineData(503, "AI_PROVIDER_ERROR")]
    public async Task Groq_http_failures_are_explicit(int status, string expected)
    {
        var client = Client(new Handler(_ => Task.FromResult(new HttpResponseMessage((HttpStatusCode)status))));
        var act = () => client.PlanAsync([new("user", "hello")], default);
        (await act.Should().ThrowAsync<AssistantProviderException>()).Which.Code.Should().Be(expected);
    }

    [Fact]
    public async Task Missing_key_does_not_call_Groq()
    {
        var client = Client(new Handler(_ => throw new Exception("No network expected")), "");
        var act = () => client.PlanAsync([new("user", "hello")], default);
        (await act.Should().ThrowAsync<AssistantProviderException>()).Which.Code.Should().Be("AI_UNAVAILABLE");
    }

    [Theory]
    [InlineData("not json")]
    [InlineData("null")]
    public async Task Invalid_model_json_is_rejected(string content)
    {
        var client = Client(new Handler(_ => Task.FromResult(Response(content))));
        var act = () => client.PlanAsync([new("user", "hello")], default);
        (await act.Should().ThrowAsync<AssistantProviderException>()).Which.Code.Should().Be("AI_INVALID_RESPONSE");
    }

    [Fact]
    public async Task Cms_retrieval_matches_vietnamese_without_accents_and_ignores_inactive_pages()
    {
        await using var f = await AssistantTestFixture.CreateAsync();
        f.Db.CmsPages.AddRange(new CmsPage { Id = 2, Title = "Giấy tờ", Slug = "giay-to", Content = "Khách thuê cần giấy phép lái xe hợp lệ.", UpdatedBy = 3 },
            new CmsPage { Id = 3, Title = "Giấy tờ cũ", Slug = "old", Content = "Giấy tờ cũ", IsActive = false, UpdatedBy = 3 });
        await f.Db.SaveChangesAsync();
        var result = await new CmsAssistantRetrievalClient(f.Db).RetrieveAsync("giay phep lai xe", default);
        result.Should().ContainSingle().Which.Id.Should().Be(2);
        var hit = result.Single();
        (await f.Db.CmsPages.SingleAsync(x => x.Id == hit.Id)).Content.Should().Contain(hit.Excerpt);
        (await new CmsAssistantRetrievalClient(f.Db).RetrieveAsync("xin chao", default)).Should().BeEmpty();
    }

    [Fact]
    public async Task Provider_cannot_set_evidence_free_flag_in_its_json()
    {
        var completion = JsonSerializer.Deserialize<AssistantCompletion>("{\"Content\":\"test\",\"Sources\":[],\"SuggestHandoff\":false,\"EvidenceFree\":true}");
        completion!.EvidenceFree.Should().BeFalse();
    }

    private static HttpResponseMessage Response(string content) => new(HttpStatusCode.OK)
    {
        Content = JsonContent.Create(new { choices = new[] { new { finish_reason = "stop", message = new { content } } } })
    };
    private static GroqAssistantClient Client(Handler handler, string key = "test-key") => new(new Factory(handler),
        new ConfigurationBuilder().AddInMemoryCollection(new Dictionary<string, string?> { ["GROQ_API_KEY"] = key }).Build());
    private sealed class Factory(Handler handler) : IHttpClientFactory { public HttpClient CreateClient(string name) => new(handler, false); }
    private sealed class Handler(Func<HttpRequestMessage, Task<HttpResponseMessage>> send) : HttpMessageHandler
    {
        protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken) => send(request);
    }
}
