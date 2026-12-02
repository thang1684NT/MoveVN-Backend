using System.Net;
using System.Net.Http.Json;
using System.Text.Json;
using FluentAssertions;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.Logging.Abstractions;
using MoveVN.Application.Modules.Assistant;
using MoveVN.Infrastructure.Services.Assistant;

namespace MoveVN.Tests;

public class AssistantTokenEfficiencyTests
{
    [Theory]
    [InlineData("matching", 0)]
    [InlineData("missing", 1)]
    [InlineData("changed_text", 1)]
    [InlineData("changed_version", 1)]
    [InlineData("changed_hash", 1)]
    [InlineData("source_changed", 1)]
    [InlineData("body_forgery", 1)]
    [InlineData("composed_text", 1)]
    public async Task Worker_reuses_only_a_receipt_for_exact_final_text_and_current_sources(string kind, int expectedVerifications)
    {
        await using var f = await AssistantTestFixture.CreateAsync();
        var calls = new List<string>();
        var client = Client(async request =>
        {
            var path = request.RequestUri!.AbsolutePath;
            calls.Add(path);
            if (path == "/assistant/plan") return Ok(new AssistantPlan("rental documents", []));
            if (path == "/assistant/retrieve") return Ok(new[] { new AssistantRetrievalHit(1, 1, "Bring a valid driving license.") });
            if (path == "/assistant/verify") return Ok(new AssistantVerification(true, "SUPPORTED"));
            path.Should().Be("/assistant/complete");
            using var body = JsonDocument.Parse(await request.Content!.ReadAsStringAsync());
            var sources = body.RootElement.GetProperty("sources").Deserialize<List<AssistantSource>>(AssistantService.Json)!;
            var stampSources = sources.Select(s => kind switch {
                "changed_version" => s with { Version = s.Version + 1 },
                "changed_hash" => s with { ContentHash = "changed" },
                _ => s }).ToList();
            var question = body.RootElement.GetProperty("history").EnumerateArray().Last().GetProperty("content").GetString()!;
            var digest = AssistantVerificationReceipt.Create(kind == "changed_text" ? "Other answer" : "Bring a valid driving license.", stampSources, question);
            var response = Ok(new { content = "Bring a valid driving license.", sources = new[] { new { id = 1, version = 1 } },
                suggestHandoff = false, verificationDigest = digest, policyVerified = true });
            if (kind is not ("missing" or "body_forgery")) response.Headers.Add("X-Assistant-Verified-Digest", digest);
            if (kind == "source_changed")
            {
                var page = await f.Db.CmsPages.SingleAsync(x => x.Id == 1);
                page.Content += " Foreign documents require staff review.";
                await f.Db.SaveChangesAsync();
            }
            return response;
        });
        var conversation = await f.Service().CreateAsync(1, default);
        var message = await f.Service().SendAsync(conversation.Id, 1, new(Guid.NewGuid(), kind == "composed_text"
            ? "Which rental documents are required with a foreign driving licence?" : "Which rental documents are required?"), default);
        var processor = new AssistantProcessor(f.Db, f.Session(), client, new PythonAssistantRetrievalClient(f.Db, client),
            f.Provider, f.Notifications, NullLogger<AssistantProcessor>.Instance);
        await processor.ProcessMessageAsync(message.Id, default);
        var result = await f.Service().GetMessageAsync(conversation.Id, message.Id, 1, default);
        result.Status.Should().Be("Completed");
        result.Answer!.Content.Should().StartWith("Bring a valid driving license.");
        if (kind == "composed_text") result.Answer.Content.Should().Contain("Would you like staff");
        calls.Count(path => path == "/assistant/verify").Should().Be(expectedVerifications);
        JsonSerializer.Serialize(result.Answer, AssistantService.Json).Should().NotContain("verificationDigest");
    }

    [Fact]
    public async Task Public_listing_guide_does_not_get_replaced_by_the_previous_rental_date_question()
    {
        await using var f = await AssistantTestFixture.CreateAsync();
        const string text = "1. Nhập thông tin xe và hình ảnh.\n2. Tải giấy tờ xe để kiểm chứng.\n3. Gửi tin đăng và chờ kiểm duyệt.";
        var page = await f.Db.CmsPages.SingleAsync(x => x.Id == 1);
        page.Title = "Đăng xe"; page.Slug = "dang-xe"; page.Content = text; page.ContentType = "FAQ";
        await f.Db.SaveChangesAsync();
        var conversation = await f.Service().CreateAsync(1, default);
        var session = f.Session();
        var store = new ConversationContextStore(f.Db, session);
        var state = await store.LoadAsync(conversation.Id, 1, default);
        state.Memory.BlockedFields.Add(new("dates", "date", Guid.NewGuid()));
        state.Memory.PendingQuestion = "Bạn muốn nhận xe ngày nào?";
        state.ActiveFilters["province"] = "Đà Nẵng";
        await store.SaveAsync(conversation.Id, 1, state, default);
        var verificationCalls = 0;
        var client = Client(async request =>
        {
            if (request.RequestUri!.AbsolutePath == "/assistant/plan")
                return Ok(new AssistantPlan("đăng xe", []) { Intent = "KNOWLEDGE_GUIDE", PolicyQuery = "hướng dẫn đăng xe" });
            if (request.RequestUri.AbsolutePath == "/assistant/retrieve")
                return Ok(new[] { new AssistantRetrievalHit(1, 1, text) });
            if (request.RequestUri.AbsolutePath == "/assistant/verify")
            {
                verificationCalls++;
                return Ok(new AssistantVerification(true, "SUPPORTED"));
            }
            using var body = JsonDocument.Parse(await request.Content!.ReadAsStringAsync());
            var sources = body.RootElement.GetProperty("sources").Deserialize<List<AssistantSource>>(AssistantService.Json)!;
            var response = Ok(new AssistantCompletion(text, [new(1, 1)], false));
            response.Headers.Add("X-Assistant-Verified-Digest", AssistantVerificationReceipt.Create(text, sources, "đăng xe gồm các bước nào"));
            return response;
        });
        var message = await f.Service().SendAsync(conversation.Id, 1, new(Guid.NewGuid(), "đăng xe gồm các bước nào"), default);
        await new AssistantProcessor(f.Db, session, client, new PythonAssistantRetrievalClient(f.Db, client), f.Provider,
            f.Notifications, NullLogger<AssistantProcessor>.Instance, contextStore: store).ProcessMessageAsync(message.Id, default);
        var result = await f.Service().GetMessageAsync(conversation.Id, message.Id, 1, default);
        result.Status.Should().Be("Completed");
        result.Answer!.Content.Should().Be(text);
        result.Answer.Cards.Should().BeEmpty();
        verificationCalls.Should().Be(0);
        (await store.LoadAsync(conversation.Id, 1, default)).Memory.BlockedFields.Should().Contain(field => field.Field == "dates");
    }

    [Fact]
    public void Receipt_matches_python_utf8_and_utc_protocol()
    {
        AssistantSource source = new(1, 2, "Giấy tờ", "documents",
            "Cần giấy phép lái xe hợp lệ. Giấy tờ nước ngoài cần nhân viên kiểm tra.") {
            PolicyKey = "documents", PolicyScope = "rental", ContentHash = "snapshot-1",
            EffectiveFromUtc = new DateTime(2026, 1, 1, 0, 0, 0, DateTimeKind.Utc) };
        AssistantVerificationReceipt.Create("Cần giấy phép lái xe.", [source])
            .Should().Be("24e31561ecb5fafbbf2a32b9868bef9762e3b4a0805a9e9c55a174451f4424cb");
    }

    [Fact]
    public void Receipts_are_order_independent_and_bind_excerpts_versions_scope_and_hashes()
    {
        AssistantSource first = new(1, 2, "Policy", "policy", "A licence is required.") { ContentHash = "one", PolicyScope = "domestic" };
        AssistantSource second = new(2, 2, "Exception", "exception", "Foreign documents require staff review.");
        var digest = AssistantVerificationReceipt.Create("Answer", [first, second]);
        AssistantVerificationReceipt.Matches(digest, "Answer", [second, first]).Should().BeTrue();
        AssistantVerificationReceipt.Matches(digest, "Changed answer", [first, second]).Should().BeFalse();
        foreach (var changed in new[] { first with { Version = 3 }, first with { ContentHash = "new" },
            first with { Excerpt = "Other exception" }, first with { PolicyScope = "foreign" } })
            AssistantVerificationReceipt.Matches(digest, "Answer", [changed, second]).Should().BeFalse();
    }

    private static HttpResponseMessage Ok(object body) => new(HttpStatusCode.OK) { Content = JsonContent.Create(body, options: AssistantService.Json) };
    private static HttpAssistantClient Client(Func<HttpRequestMessage, Task<HttpResponseMessage>> handler) => new(new Factory(handler),
        new ConfigurationBuilder().AddInMemoryCollection(new Dictionary<string, string?> {
            ["Assistant:BaseUrl"] = "https://ai.test.invalid", ["Assistant:ApiKey"] = "test-internal" }).Build());
    private sealed class Factory(Func<HttpRequestMessage, Task<HttpResponseMessage>> handler) : IHttpClientFactory
    {
        public HttpClient CreateClient(string name) => new(new Handler(handler));
    }
    private sealed class Handler(Func<HttpRequestMessage, Task<HttpResponseMessage>> handler) : HttpMessageHandler
    {
        protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken ct) => handler(request);
    }
}
