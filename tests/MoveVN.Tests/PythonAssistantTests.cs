using System.Net;
using System.Net.Http.Json;
using System.Text.Json;
using FluentAssertions;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.Logging.Abstractions;
using MoveVN.Application.Modules.Assistant;
using MoveVN.Domain.Entities;
using MoveVN.Infrastructure.Services.Assistant;

namespace MoveVN.Tests;

public class PythonAssistantTests
{
    [Theory]
    [InlineData(60, 18000)]
    [InlineData(25, 7000)]
    public async Task Planner_can_use_a_fallback_window_without_spending_the_finalization_reserve(int turnSeconds, int capMs)
    {
        using var turn = new AssistantTurnExecution(Guid.NewGuid(), Guid.NewGuid(), 1, Guid.NewGuid(), 1,
            DateTime.UtcNow, DateTime.UtcNow.AddSeconds(turnSeconds), 0, null, 0);
        var client = Client(request =>
        {
            var budgetMs = int.Parse(request.Headers.GetValues("X-Assistant-Budget-Ms").Single());
            budgetMs.Should().BeInRange(capMs - 1000, capMs);
            return Task.FromResult(Ok(new { query = "xe", tools = Array.Empty<object>(), policyQuery = (string?)null }));
        });
        await client.PlanAsync([new("user", "2 triệu thì sao")], default);
    }
    [Theory]
    [InlineData(503, "AI_UNAVAILABLE")]
    [InlineData(502, "AI_INVALID_KEY")]
    [InlineData(429, "AI_RATE_LIMITED")]
    [InlineData(504, "AI_TIMEOUT")]
    [InlineData(502, "AI_INVALID_SOURCE")]
    [InlineData(502, "AI_MISSING_SOURCES")]
    [InlineData(503, "AI_TOOLS_UNSUPPORTED")]
    public async Task Python_error_codes_are_preserved_without_exposing_details(int status, string code)
    {
        var client = Client(_ => Task.FromResult(new HttpResponseMessage((HttpStatusCode)status)
            { Content = JsonContent.Create(new { detail = code }) }));
        var act = () => client.PlanAsync([new("user", "hello")], default);
        (await act.Should().ThrowAsync<AssistantProviderException>()).Which.Code.Should().Be(code);
    }

    [Fact]
    public async Task Arbitrary_python_errors_are_not_forwarded()
    {
        var client = Client(_ => Task.FromResult(new HttpResponseMessage(HttpStatusCode.InternalServerError)
            { Content = JsonContent.Create(new { detail = "private information" }) }));
        var act = () => client.PlanAsync([new("user", "hello")], default);
        (await act.Should().ThrowAsync<AssistantProviderException>()).Which.Code.Should().Be("AI_PROVIDER_ERROR");
    }

    [Fact]
    public async Task Only_active_cms_documents_are_sent_to_python()
    {
        await using var f = await AssistantTestFixture.CreateAsync();
        f.Db.CmsPages.Add(new CmsPage { Id = 2, Title = "Hidden", Slug = "hidden", Content = "private draft", IsActive = false, UpdatedBy = 3 });
        await f.Db.SaveChangesAsync();
        var client = Client(async request =>
        {
            request.RequestUri!.AbsolutePath.Should().Be("/assistant/retrieve");
            request.Headers.GetValues("X-API-Key").Should().ContainSingle().Which.Should().Be("test-internal");
            var body = await request.Content!.ReadAsStringAsync();
            body.Should().NotContain("private draft");
            using var json = JsonDocument.Parse(body);
            json.RootElement.GetProperty("documents").GetArrayLength().Should().Be(1);
            json.RootElement.GetProperty("documents")[0].GetProperty("content").GetString().Should().Be("Bring a valid driving license.");
            return Ok(new[] { new AssistantRetrievalHit(1, 1, "Bring a valid driving license.") });
        });
        (await new PythonAssistantRetrievalClient(f.Db, client).RetrieveAsync("license", default)).Should().ContainSingle();
    }

    [Fact]
    public async Task Http_completion_allows_greeting_but_not_provider_controlled_evidence_flag()
    {
        var client = Client(_ => Task.FromResult(Ok(new { content = "Hello", sources = Array.Empty<object>(), suggestHandoff = false, evidenceFree = true })));
        var empty = new AssistantGenerationRequest([new("user", "hello")], [], []);
        (await client.CompleteAsync(empty, default)).EvidenceFree.Should().BeTrue();
        var grounded = empty with { Sources = [new(1, 1, "Policy", "policy", "Policy text")] };
        (await client.CompleteAsync(grounded, default)).EvidenceFree.Should().BeFalse();
        var forged = Client(_ => Task.FromResult(Ok(new { content = "Hello", sources = new[] { new { id = 999, version = 1 } }, suggestHandoff = false, evidenceFree = true })));
        (await forged.CompleteAsync(empty, default)).EvidenceFree.Should().BeFalse();
    }

    [Theory]
    [InlineData(false, false, "Completed", null)]
    [InlineData(true, false, "Completed", null)]
    [InlineData(false, true, "Failed", "AI_INVALID_RESPONSE")]
    public async Task Worker_uses_python_contract_and_checks_sources_before_saving(bool greeting, bool forgedSource, string status, string? error)
    {
        await using var f = await AssistantTestFixture.CreateAsync();
        var paths = new List<string>();
        var client = Client(async request =>
        {
            var path = request.RequestUri!.AbsolutePath;
            paths.Add(path);
            if (path == "/assistant/plan") return Ok(new AssistantPlan(greeting ? "hello" : "license", []));
            if (path == "/assistant/retrieve") return Ok(greeting ? Array.Empty<AssistantRetrievalHit>()
                : new[] { new AssistantRetrievalHit(1, 1, "Bring a valid driving license.") });
            if (path == "/assistant/verify") return Ok(new AssistantVerification(true, "SUPPORTED"));
            path.Should().Be("/assistant/complete");
            using var body = JsonDocument.Parse(await request.Content!.ReadAsStringAsync());
            body.RootElement.GetProperty("sources").GetArrayLength().Should().Be(greeting ? 0 : 1);
            return Ok(new AssistantCompletion(greeting ? "Hello" : "Bring a valid driving license.",
                greeting ? [] : [new(forgedSource ? 999 : 1, 1)], true));
        });
        var conversation = await f.Service().CreateAsync(1, default);
        var message = await f.Service().SendAsync(conversation.Id, 1, new(Guid.NewGuid(), greeting ? "hello" : "Which rental documents are required?"), default);
        var processor = new AssistantProcessor(f.Db, f.Session(), client, new PythonAssistantRetrievalClient(f.Db, client),
            f.Provider, f.Notifications, NullLogger<AssistantProcessor>.Instance);
        await processor.ProcessMessageAsync(message.Id, default);
        var result = await f.Service().GetMessageAsync(conversation.Id, message.Id, 1, default);
        result.Status.Should().Be(status);
        result.ErrorCode.Should().Be(error);
        if (error == null)
        {
            if (greeting)
            {
                result.Answer!.Outcome.Should().Be("small_talk");
                result.Answer.Sources.Should().BeEmpty();
                result.Answer.Actions.Should().BeEmpty();
            }
            else
            {
                result.Answer!.Content.Should().Be("Bring a valid driving license.");
                result.Answer.Actions.Should().ContainSingle().Which.Type.Should().Be("RequestHandoff");
            }
            (await f.Db.SupportTickets.CountAsync()).Should().Be(0);
        }
        else result.Answer.Should().BeNull();
        await processor.ProcessMessageAsync(message.Id, default);
        if (greeting) paths.Should().BeEmpty();
        else paths.Should().Equal(forgedSource ? ["/assistant/plan", "/assistant/retrieve", "/assistant/complete"] : ["/assistant/plan", "/assistant/retrieve", "/assistant/complete", "/assistant/verify"]);
    }

    [Fact]
    public async Task Mixed_request_uses_semantic_policy_query_alongside_catalog_tool()
    {
        await using var f = await AssistantTestFixture.CreateAsync();
        var retrieved = false;
        var tools = new MixedRequestTools();
        var client = Client(async request =>
        {
            if (request.RequestUri!.AbsolutePath == "/assistant/plan")
                return Ok(new AssistantPlan("Mazda 3", [new("vehicles.search", JsonSerializer.SerializeToElement(new { keyword = "Mazda 3" }))])
                    { PolicyQuery = "required documents for self drive rental" });
            if (request.RequestUri.AbsolutePath == "/assistant/verify") return Ok(new AssistantVerification(true, "SUPPORTED"));
            using var body = JsonDocument.Parse(await request.Content!.ReadAsStringAsync());
            if (request.RequestUri.AbsolutePath == "/assistant/retrieve")
            {
                body.RootElement.GetProperty("query").GetString().Should().Be("required documents for self drive rental");
                retrieved = true;
                return Ok(new[] { new AssistantRetrievalHit(1, 1, "Bring a valid driving license.") });
            }
            body.RootElement.GetProperty("sources").GetArrayLength().Should().Be(1);
            body.RootElement.GetProperty("toolResults").GetArrayLength().Should().Be(1);
            return Ok(new AssistantCompletion("Bring a valid driving license.", [new(1, 1)], false));
        });
        var conversation = await f.Service().CreateAsync(1, default);
        var message = await f.Service().SendAsync(conversation.Id, 1, new(Guid.NewGuid(), "có Mazda 3 ko và cần mang gì"), default);
        var processor = new AssistantProcessor(f.Db, f.Session(), client, new PythonAssistantRetrievalClient(f.Db, client),
            tools, f.Notifications, NullLogger<AssistantProcessor>.Instance);
        await processor.ProcessMessageAsync(message.Id, default);
        retrieved.Should().BeTrue();
        tools.Called.Should().BeTrue();
        (await f.Service().GetMessageAsync(conversation.Id, message.Id, 1, default)).Status.Should().Be("Completed");
    }

    private sealed class MixedRequestTools : IAssistantTools
    {
        public bool Called { get; private set; }
        public Task<AssistantToolResult> ExecuteAsync(long userId, AssistantToolCall call, CancellationToken ct)
        {
            Called = true;
            call.Name.Should().Be("vehicles.search");
            return Task.FromResult(new AssistantToolResult(call.Name, JsonSerializer.SerializeToElement(new { items = Array.Empty<object>(), lookupStatus = "empty" })));
        }
    }

    private static HttpResponseMessage Ok(object value) => new(HttpStatusCode.OK) { Content = JsonContent.Create(value) };
    private static HttpAssistantClient Client(Func<HttpRequestMessage, Task<HttpResponseMessage>> send) => new(new Factory(send),
        new ConfigurationBuilder().AddInMemoryCollection(new Dictionary<string, string?>
        { ["Assistant:BaseUrl"] = "http://127.0.0.1:8001", ["Assistant:ApiKey"] = "test-internal" }).Build());
    private sealed class Factory(Func<HttpRequestMessage, Task<HttpResponseMessage>> send) : IHttpClientFactory
    {
        public HttpClient CreateClient(string name) => new(new Handler(send));
    }
    private sealed class Handler(Func<HttpRequestMessage, Task<HttpResponseMessage>> send) : HttpMessageHandler
    {
        protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken ct) => send(request);
    }
}
